using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Xaml.Media.Imaging;

using Windows.Graphics.Imaging;

using WinQuickLook.Components;

namespace WinQuickLook.Preview.Handlers;

internal sealed class ImagePreviewHandler(bool probe = false) : IPreviewHandler
{
    private const int MaxDecodeSize = 4096;

    private static readonly Lazy<HashSet<string>> s_extensions = new(() =>
        BitmapDecoder.GetDecoderInformationEnumerator().SelectMany(codec => codec.FileExtensions)
            .ToHashSet(StringComparer.OrdinalIgnoreCase));

    public bool CanHandle(PreviewContext context) => probe
        ? context.CanProbe && context.Size > 0 && !IsKnownImage(context.Extension)
        : !context.IsDirectory && IsKnownImage(context.Extension);

    private static bool IsKnownImage(string extension) => extension.ToLowerInvariant() is
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" or ".png" or ".bmp" or ".gif" or ".tif" or ".tiff" or ".ico" or
        ".webp" or ".heic" or ".heif" or ".avif" or ".jxr";

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = File.Open(context.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (probe && !await Task.Run(() => IsCandidate(stream, context.Extension), cancellationToken))
        {
            throw new InvalidDataException("No matching image codec or signature.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var input = stream.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (decoder.FrameCount > 1 && context.Extension.Equals(".ico", StringComparison.OrdinalIgnoreCase))
        {
            var largest = await GetLargestFrameAsync(decoder, cancellationToken);
            using var bitmap = await largest.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                ScaleTo(largest.PixelWidth, largest.PixelHeight, MaxDecodeSize), ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.ColorManageToSRgb).AsTask(cancellationToken);
            var source = new SoftwareBitmapSource();
            try
            {
                await source.SetBitmapAsync(bitmap).AsTask(cancellationToken);
                return ImagePreview.Create(context, source,
                    new PreviewSize(largest.PixelWidth, largest.PixelHeight, PreviewSizeKind.Image));
            }
            catch
            {
                source.Dispose();
                throw;
            }
        }

        var width = decoder.OrientedPixelWidth;
        var height = decoder.OrientedPixelHeight;
        var image = CreateBitmap(width, height, MaxDecodeSize);

        input.Seek(0);
        await image.SetSourceAsync(input).AsTask(cancellationToken);

        return ImagePreview.Create(context, image, new PreviewSize(width, height, PreviewSizeKind.Image));
    }

    // Icons hold one picture in several sizes, in no fixed order. The same size can come with fewer colors
    // for old displays, and the decoder does not tell the color depth.
    internal static async Task<BitmapFrame> GetLargestFrameAsync(BitmapDecoder decoder, CancellationToken cancellationToken)
    {
        var largest = await decoder.GetFrameAsync(0).AsTask(cancellationToken);
        for (var i = 1u; i < decoder.FrameCount; i++)
        {
            var frame = await decoder.GetFrameAsync(i).AsTask(cancellationToken);
            var area = (ulong)frame.PixelWidth * frame.PixelHeight;
            var largestArea = (ulong)largest.PixelWidth * largest.PixelHeight;
            if (area > largestArea || (area == largestArea && area <= 256 * 256 &&
                await CountColorsAsync(frame, cancellationToken) > await CountColorsAsync(largest, cancellationToken)))
            {
                largest = frame;
            }
        }

        return largest;
    }

    private static async Task<int> CountColorsAsync(BitmapFrame frame, CancellationToken cancellationToken)
    {
        var data = await frame.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(cancellationToken);
        return new HashSet<int>(MemoryMarshal.Cast<byte, int>(data.DetachPixelData()).ToArray()).Count;
    }

    internal static BitmapTransform ScaleTo(uint width, uint height, int limit)
    {
        var scale = Math.Min(1, (double)limit / Math.Max(width, height));
        return new BitmapTransform
        {
            ScaledWidth = (uint)Math.Max(1, Math.Round(width * scale)),
            ScaledHeight = (uint)Math.Max(1, Math.Round(height * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant
        };
    }

    internal static bool IsCandidate(Stream stream, string extension)
    {
        if (s_extensions.Value.Contains(extension))
        {
            return true;
        }

        // Only ask Windows to decode a misnamed file if the header resembles an image.
        Span<byte> header = stackalloc byte[12];
        var count = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        if (count < header.Length)
        {
            return false;
        }

        return header is [0x89, 0x50, 0x4e, 0x47, ..] or [0xff, 0xd8, 0xff, ..] or
            [0, 0, 1, 0, ..] or [0x49, 0x49, 0xbc, 1, ..] ||
            header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8) || header.StartsWith("BM"u8) ||
            header.StartsWith("II*\0"u8) || header.StartsWith("MM\0*"u8) ||
            (header.StartsWith("RIFF"u8) && header[8..].SequenceEqual("WEBP"u8)) ||
            header[4..].StartsWith("ftyphei"u8) || header[4..].StartsWith("ftypavi"u8) || header[4..].StartsWith("ftypmif1"u8);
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
