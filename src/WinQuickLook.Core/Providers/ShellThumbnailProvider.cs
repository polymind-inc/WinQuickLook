using System;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

using WinQuickLook.Extensions;
using WinQuickLook.Interop;

namespace WinQuickLook.Providers;

public class ShellThumbnailProvider
{
    public BitmapSource? GetImage(FileSystemInfo fileSystemInfo)
    {
        var hr = PInvoke.SHCreateItemFromParsingName(fileSystemInfo.FullName, null, out IShellItem? shellItem);

        using var itemScope = new ComScope(shellItem);

        // ReSharper disable once SuspiciousTypeConversion.Global
        if (hr.Failed || shellItem is not IShellItemImageFactory imageFactory)
        {
            return null;
        }

        var size = new SIZE { cx = 256, cy = 256 };

        hr = imageFactory.GetImage(size, SIIGBF.SIIGBF_BIGGERSIZEOK, out var bitmapHandle);

        using var bitmap = bitmapHandle;

        if (hr.Failed || bitmap is null || bitmap.IsInvalid)
        {
            return null;
        }

        try
        {
            return Imaging.CreateBitmapSourceFromHBitmap(bitmap.DangerousGetHandle(), IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions())
                          .AsFreeze();
        }
        catch
        {
            // ignored
            return null;
        }
    }
}
