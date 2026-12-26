using System;

using Windows.Graphics;

using WinQuickLook.Preview;

namespace WinQuickLook.Services;

internal static class PreviewBounds
{
    public const int MinWidth = 420;
    public const int MinHeight = 320;

    // Leaves room for the dimensions and file size below the name of a small image.
    private const int MinImageWidth = 480;

    public static SizeInt32 RememberNormalSize(SizeInt32 normal, uint dpi, PreviewSize? previous, SizeInt32 current) =>
        current.Equals(Fit(normal, dpi, previous)) ? normal : current;

    public static SizeInt32 Fit(SizeInt32 normal, uint dpi, PreviewSize? preferred)
    {
        if (preferred is not { Width: > 0, Height: > 0 } size ||
            !double.IsFinite(size.Width) || !double.IsFinite(size.Height))
        {
            return normal;
        }

        var scale = dpi / 96d;
        var width = size.Width * scale;
        var height = size.Height * scale;
        var minWidth = MinWidth;
        if (size.Kind == PreviewSizeKind.Image)
        {
            minWidth = MinImageWidth;
            // Bitmap dimensions are physical pixels.
            width = size.Width + 48 * scale;
            height = size.Height + 96 * scale;
            if (width > normal.Width || height > normal.Height)
            {
                // Large images fill the window, so it takes their shape. The title bar and frame need the rest.
                var frame = 16 * scale;
                var title = 56 * scale;
                var fit = Math.Min(1, Math.Min((normal.Width - frame) / size.Width, (normal.Height - title) / size.Height));
                width = size.Width * fit + frame;
                height = size.Height * fit + title;
            }
        }
        else if (size.Kind == PreviewSizeKind.Text)
        {
            if (width > normal.Width)
            {
                return normal;
            }
        }
        else if (size.Kind != PreviewSizeKind.Window)
        {
            // Fit the content, excluding the window frame and tall title bar.
            var frame = 16 * scale;
            var title = 64 * scale;
            var fit = Math.Min((normal.Width - frame) / size.Width, (normal.Height - title) / size.Height);
            var factor = size.Kind switch
            {
                PreviewSizeKind.Video => Math.Min(fit, 1),
                PreviewSizeKind.Document => Math.Min(fit, scale),
                _ => fit
            };
            width = size.Width * factor + frame;
            height = size.Height * factor + title;
        }

        return new SizeInt32(
            (int)Math.Min(normal.Width, Math.Max(minWidth * scale, Math.Round(width))),
            (int)Math.Min(normal.Height, Math.Max(MinHeight * scale, Math.Round(height))));
    }

    public static SizeInt32 InitialSize(RectInt32 area, uint dpi)
    {
        var scale = dpi / 96d;

        // Give narrow displays more horizontal space, but avoid stretching across ultrawide monitors.
        var width = Math.Clamp(area.Width * 0.68, area.Height * 1.1, area.Height * 1.35);
        width = Math.Min(area.Width * 0.88, Math.Clamp(width, 840 * scale, 1440 * scale));
        var height = Math.Min(area.Height * 0.88, Math.Clamp(area.Height * 0.76, 568 * scale, 1024 * scale));
        height = Math.Min(height, width * 1.3);

        return new SizeInt32((int)Math.Round(width), (int)Math.Round(height));
    }

    public static RectInt32 Center(RectInt32 area, SizeInt32 size)
    {
        var width = Math.Min(size.Width, area.Width);
        var height = Math.Min(size.Height, area.Height);
        return new RectInt32(
            area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2,
            width, height);
    }
}
