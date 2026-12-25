using System;
using System.IO;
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
