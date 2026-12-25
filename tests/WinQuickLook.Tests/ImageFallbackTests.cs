using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Windows.Graphics.Imaging;

using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class ImageFallbackTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private readonly ImagePreviewHandler _probe = new(probe: true);

    [Theory]
    [InlineData("picture")]
    [InlineData("picture.unusual")]
    [InlineData("picture.TXT")]
    public async Task RecognizesMisnamedImagesAndRewindsTheSharedStream(string name)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw=="));
        var context = PreviewContext.Read(path);
        Assert.True(_probe.CanHandle(context));
        Assert.False(_probe.CanHandle(context with { Size = null }));
        using (var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            Assert.True(ImagePreviewHandler.IsCandidate(file, context.Extension));
            using var input = file.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(input).AsTask(TestContext.Current.CancellationToken);
            Assert.Equal(1u, decoder.PixelWidth);
        }

        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData("link.url")]
    [InlineData("app.exe")]
    [InlineData("index.HTML")]
    [InlineData("known.PNG")]
    public void SkipsExcludedAndAlreadyDecodedFormats(string name)
    {
        Assert.False(_probe.CanHandle(new PreviewContext(name, 100, default, default)));
    }

    [Fact]
    public void AcceptsExtensionsAdvertisedByInstalledCodecs()
    {
        using var stream = new MemoryStream();
        Assert.True(ImagePreviewHandler.IsCandidate(stream, ".PNG"));
    }

    [Fact]
    public async Task ShowsTheLargestPictureInAnIcon()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Icon.ico"));
        using var input = stream.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(TestContext.Current.CancellationToken);
        Assert.True(decoder.PixelWidth < 256);
        var frame = await ImagePreviewHandler.GetLargestFrameAsync(decoder, TestContext.Current.CancellationToken);
        Assert.Equal(256u, frame.PixelWidth);
    }

    [Theory]
    [InlineData(256, 256, 256, 256)]
    [InlineData(16384, 8192, 4096, 2048)]
    [InlineData(1, 20000, 1, 4096)]
    public void LimitsTheDecodedSizeOfIcons(uint width, uint height, uint expectedWidth, uint expectedHeight)
    {
        var transform = ImagePreviewHandler.ScaleTo(width, height, 4096);
        Assert.Equal((expectedWidth, expectedHeight), (transform.ScaledWidth, transform.ScaledHeight));
    }

    [Theory]
    [InlineData(16, 1, 32, 1)]
    [InlineData(32, 1, 32, 200)]
    [InlineData(32, 200, 32, 1)]
    public async Task PrefersLargeAndColorfulIconPictures(int height, int colors, int otherHeight, int otherColors)
    {
        // Both pictures are 32 pixels wide.
        byte[][] pictures = [Picture(32, height, colors), Picture(32, otherHeight, otherColors)];
        int[] heights = [height, otherHeight];
        using var icon = new MemoryStream();
        using var writer = new BinaryWriter(icon);
        writer.Write([0, 0, 1, 0, 2, 0]);
        var offset = 6 + 2 * 16;
        for (var i = 0; i < 2; i++)
        {
            writer.Write([32, (byte)heights[i], 0, 0, 1, 0, 32, 0]);
            writer.Write(pictures[i].Length);
            writer.Write(offset);
            offset += pictures[i].Length;
        }

        writer.Write(pictures[0]);
        writer.Write(pictures[1]);
        writer.Flush();
        icon.Position = 0;
        using var input = icon.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(TestContext.Current.CancellationToken);
        var frame = await ImagePreviewHandler.GetLargestFrameAsync(decoder, TestContext.Current.CancellationToken);
        Assert.Equal((32u, 32u), (frame.PixelWidth, frame.PixelHeight));
        var pixels = (await frame.GetPixelDataAsync().AsTask(TestContext.Current.CancellationToken)).DetachPixelData();
        Assert.Equal(Math.Max(colors, otherColors), pixels.Chunk(4).Select(pixel => pixel[0]).Distinct().Count());

        static byte[] Picture(int width, int height, int colors)
        {
            // An icon stores a bitmap header with twice the height, the pixels and a one-bit mask.
            var bytes = new byte[40 + width * height * 4 + width / 8 * height];
            bytes[0] = 40;
            bytes[4] = (byte)width;
            bytes[8] = (byte)(height * 2);
            bytes[12] = 1;
            bytes[14] = 32;
            for (var i = 0; i < width * height; i++)
            {
                bytes[40 + i * 4] = (byte)(i % colors);
                bytes[43 + i * 4] = 255;
            }

            return bytes;
        }
    }

    [Fact]
    public async Task SkipsOrdinaryTextAndReleasesCorruptAndCancelledImages()
    {
        using var text = new MemoryStream("an ordinary text file"u8.ToArray());
        Assert.False(ImagePreviewHandler.IsCandidate(text, ".unknown"));
        var path = Path.Combine(_folder.FullName, "corrupt.sample");
        File.WriteAllBytes(path, "GIF89a\0broken data"u8.ToArray());
        var context = PreviewContext.Read(path);
        var service = new PreviewService(new TextPreviewHandler(), _probe, new TextPreviewHandler(fallback: true),
            new FileSystemHandler());
        await service.ShowAsync(path);
        Assert.Equal(PreviewSize.Summary, service.Session?.PreferredSize);
        await service.CloseAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _probe.CreateAsync(context, new CancellationToken(true)).AsTask());
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
