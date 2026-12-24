using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Xaml.Media.Imaging;

using Windows.Graphics.Imaging;

using WinQuickLook.Components;

namespace WinQuickLook.Preview.Handlers;

internal sealed class ImagePreviewHandler : IPreviewHandler
{
    private const int MaxDecodeSize = 4096;

    public bool CanHandle(PreviewContext context) => !context.IsDirectory && context.Extension.ToLowerInvariant() is
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" or ".png" or ".bmp" or ".gif" or ".tif" or ".tiff" or ".ico" or
        ".webp" or ".heic" or ".heif" or ".avif" or ".jxr";

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        using var stream = File.Open(context.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var input = stream.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken);
        var width = decoder.OrientedPixelWidth;
        var height = decoder.OrientedPixelHeight;
        var image = CreateBitmap(width, height, MaxDecodeSize);

        input.Seek(0);
        await image.SetSourceAsync(input).AsTask(cancellationToken);

        return ImagePreview.Create(context, image, new PreviewSize(width, height, PreviewSizeKind.Image));
    }

    internal static BitmapImage CreateBitmap(uint width, uint height, int limit)
    {
        var size = DecodeSize(width, height, limit);
        return new BitmapImage { DecodePixelWidth = size.Width, DecodePixelHeight = size.Height };
    }

    internal static (int Width, int Height) DecodeSize(uint width, uint height, int limit)
    {
        // Leave the shorter side unspecified so the decoder preserves the aspect ratio.
        if (Math.Max(width, height) <= limit)
        {
            return (0, 0);
        }

        return width >= height ? (limit, 0) : (0, limit);
    }
}
