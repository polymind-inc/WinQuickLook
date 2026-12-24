using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace WinQuickLook.Shell;

internal sealed partial class ShellPreviewSource : IDisposable
{
    private ComObject? _stream;

    // CsWin32 normally shares COM wrappers. Only a unique wrapper can be
    // released deterministically to close the file after the handler unloads.
    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial HRESULT SHCreateStreamOnFileW(string path, STGM mode,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IStream>))] out IStream stream);

    public void Initialize(object handler, string path)
    {
        switch (handler)
        {
            case IInitializeWithStream initializer:
                SHCreateStreamOnFileW(path, STGM.STGM_READ | STGM.STGM_SHARE_DENY_NONE, out var stream).ThrowOnFailure();
                _stream = (ComObject)(object)stream;
                initializer.Initialize(stream, 0).ThrowOnFailure();
                break;
            case IInitializeWithItem initializer:
                PInvoke.SHCreateItemFromParsingName(path, null, out IShellItem item).ThrowOnFailure();
                initializer.Initialize(item, 0).ThrowOnFailure();
                break;
            case IInitializeWithFile initializer:
                initializer.Initialize(path, 0).ThrowOnFailure();
                break;
            default:
                throw new NotSupportedException();
        }
    }

    public void Dispose()
    {
        _stream?.FinalRelease();
        _stream = null;
    }
}
