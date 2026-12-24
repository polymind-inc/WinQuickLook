using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace WinQuickLook.Shell;

internal sealed partial class ShellPreviewSource : IDisposable
{
    private ComObject? _source;

    // CsWin32 normally shares COM wrappers. Only a unique wrapper can be
    // released deterministically to close the file after the handler unloads.
    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial HRESULT SHCreateStreamOnFileW(string path, STGM mode,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IStream>))] out IStream stream);

    public T Initialize<T>(string path, Action unload, Func<T> activate, CancellationToken token) where T : class
    {
        var handler = activate();
        switch (handler)
        {
            case IInitializeWithStream initializer:
                SHCreateStreamOnFileW(path, STGM.STGM_READ | STGM.STGM_SHARE_DENY_NONE, out var stream).ThrowOnFailure();
                _source = (ComObject)(object)stream;
                initializer.Initialize(stream, 0).ThrowOnFailure();
                return handler;
            case IInitializeWithItem initializer:
                ShellInterfaces.SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out var item).ThrowOnFailure();
                _source = (ComObject)(object)item;
                initializer.Initialize(item, 0).ThrowOnFailure();
                return handler;
            case IInitializeWithFile:
                return InitializeFile(handler, h => ((IInitializeWithFile)h).Initialize(path, 0), unload, activate, token);
            default:
                throw new NotSupportedException();
        }
    }

    internal static T InitializeFile<T>(T handler, Func<T, HRESULT> initialize, Action unload, Func<T> activate, CancellationToken token)
    {
        var result = initialize(handler);
        if (result == HRESULT.E_ABORT)
        {
            // Word can abort the first file initialization. Retry once with a fresh handler.
            token.ThrowIfCancellationRequested();
            unload();
            token.ThrowIfCancellationRequested();
            handler = activate();
            result = initialize(handler);
        }

        result.ThrowOnFailure();
        return handler;
    }

    public void Dispose()
    {
        _source?.FinalRelease();
        _source = null;
    }
}
