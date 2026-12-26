using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

using Windows.Win32.Foundation;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;

// Apply unique marshalling to the typed outputs of the CsWin32 interfaces.
// Each query can then release its wrappers, on the calling STA for the Shell.
namespace Windows.Win32.System.Com
{
    [NativeMarshalling(typeof(UniqueComInterfaceMarshaller<IDispatch>))]
    internal partial interface IDispatch { }
}

namespace Windows.Win32.UI.Shell
{
    [NativeMarshalling(typeof(UniqueComInterfaceMarshaller<IShellView>))]
    internal partial interface IShellView { }

    [NativeMarshalling(typeof(UniqueComInterfaceMarshaller<IShellItemArray>))]
    internal partial interface IShellItemArray { }

    [NativeMarshalling(typeof(UniqueComInterfaceMarshaller<IShellItem>))]
    internal partial interface IShellItem { }
}

namespace Windows.Win32.Graphics.DirectWrite
{
    [NativeMarshalling(typeof(UniqueComInterfaceMarshaller<IDWriteFontFace>))]
    internal partial interface IDWriteFontFace { }

    [NativeMarshalling(typeof(UniqueComInterfaceMarshaller<IDWriteFontFile>))]
    internal partial interface IDWriteFontFile { }

    [NativeMarshalling(typeof(UniqueComInterfaceMarshaller<IDWriteFontFileStream>))]
    internal partial interface IDWriteFontFileStream { }

    [NativeMarshalling(typeof(UniqueComInterfaceMarshaller<IDWriteInMemoryFontFileLoader>))]
    internal partial interface IDWriteInMemoryFontFileLoader { }
}

namespace WinQuickLook.Shell
{
    // Casts to other interfaces share a wrapper. Scope only the original,
    // uniquely marshalled output and release it on the calling apartment.
    internal readonly struct UniqueComScope(object? value) : IDisposable
    {
        public void Dispose() => (value as ComObject)?.FinalRelease();
    }

    // CsWin32's generic helpers marshal these results as shared objects.
    // Use typed outputs so the generated marshallers can request unique RCWs.
    [GeneratedComInterface]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    internal partial interface IShellServiceProvider
    {
        [PreserveSig]
        HRESULT QueryService(in Guid service, in Guid iid,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IShellBrowser>))] out IShellBrowser browser);
    }

    internal static partial class ShellInterfaces
    {
        [LibraryImport("ole32.dll")]
        internal static partial HRESULT CoCreateInstance(in Guid clsid, nint outer, CLSCTX context, in Guid iid,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IShellWindows>))] out IShellWindows windows);

        [LibraryImport("ole32.dll")]
        internal static partial HRESULT CoCreateInstance(in Guid clsid, nint outer, CLSCTX context, in Guid iid,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IPreviewHandler>))] out IPreviewHandler handler);

        [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial HRESULT SHCreateItemFromParsingName(string path, nint bindContext, in Guid iid, out IShellItem item);
    }
}
