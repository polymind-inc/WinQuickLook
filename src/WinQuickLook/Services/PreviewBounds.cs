using System;

using Windows.Graphics;

using WinQuickLook.Preview;

namespace WinQuickLook.Services;

internal static class PreviewBounds
{
    public const int MinWidth = 420;
    public const int MinHeight = 320;

    public static SizeInt32 RememberNormalSize(SizeInt32 normal, uint dpi, PreviewSize? previous, SizeInt32 current) =>
        Fit(normal, dpi, previous).Equals(normal) ? current : normal;

    public static SizeInt32 Fit(SizeInt32 normal, uint dpi, PreviewSize? preferred)
    {
        if (preferred is not { } size)
        {
            return normal;
        }

        var scale = dpi / 96d;
        // Image dimensions are physical pixels. Allow for the tall title bar and margins.
        var width = size.IsImage ? size.Width + 48 * scale : size.Width * scale;
        var height = size.IsImage ? size.Height + 96 * scale : size.Height * scale;
        if (size.IsImage && (width > normal.Width || height > normal.Height))
        {
            return normal;
        }

        return new SizeInt32(
            (int)Math.Min(normal.Width, Math.Max(MinWidth * scale, Math.Round(width))),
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
