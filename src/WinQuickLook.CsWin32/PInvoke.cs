using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Windows.Win32.Foundation;
using Windows.Win32.Media.MediaFoundation;
using Windows.Win32.UI.Shell.Common;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Windows.Win32;

[SuppressMessage("ReSharper", "InconsistentNaming")]
public static partial class PInvoke
{
    // CsWin32 assigns priority 1 to the overload with an optional void* lpParam.
    [OverloadResolutionPriority(2)]
    public static unsafe HWND CreateWindowEx(WINDOW_EX_STYLE dwExStyle, string lpClassName, string lpWindowName, WINDOW_STYLE dwStyle, int X, int Y, int nWidth, int nHeight, HWND hWndParent, SafeHandle? hMenu = null, SafeHandle? hInstance = null)
    {
        return CreateWindowEx(dwExStyle, lpClassName, lpWindowName, dwStyle, X, Y, nWidth, nHeight, hWndParent, hMenu, hInstance, null);
    }

    public static unsafe HRESULT SHCreateItemWithParent(UI.Shell.IShellFolder parent, nint pidl, out UI.Shell.IShellItem item) => SHCreateItemWithParent(null, parent, in *(ITEMIDLIST*)pidl, out item);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static HRESULT MFGetAttributeSize(IMFAttributes pAttributes, in Guid guidKey, out uint punWidth, out uint punHeight) => MFGetAttribute2UINT32asUINT64(pAttributes, guidKey, out punWidth, out punHeight);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static HRESULT MFGetAttribute2UINT32asUINT64(IMFAttributes pAttributes, in Guid guidKey, out uint punHigh32, out uint punLow32)
    {
        var hr = pAttributes.GetUINT64(guidKey, out var unPacked);

        if (hr.Value < 0)
        {
            punHigh32 = 0;
            punLow32 = 0;

            return hr;
        }

        Unpack2UINT32AsUINT64(unPacked, out punHigh32, out punLow32);

        return hr;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Unpack2UINT32AsUINT64(ulong unPacked, out uint punHigh, out uint punLow)
    {
        punHigh = (uint)(unPacked >> 32);
        punLow = (uint)unPacked;
    }
}
