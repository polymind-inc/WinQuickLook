using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class BasicPreviewTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("WinQuickLook-");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadsEmbeddedFrontCoverAndReleasesFile(bool withCover)
    {
        var path = Path.Combine(_directory.FullName, "album.mp3");
        var tag = new TagLib.Id3v2.Tag { Title = "Track" };
        byte[] front = [1, 2, 3];
        if (withCover)
        {
            tag.Pictures =
            [
                new TagLib.Picture { Type = TagLib.PictureType.BackCover, MimeType = "image/png", Data = new byte[] { 4, 5 } },
                new TagLib.Picture { Type = TagLib.PictureType.FrontCover, MimeType = "image/png", Data = front }
            ];
        }

        File.WriteAllBytes(path, tag.Render().Data);
        Assert.Equal(withCover ? front : null, MediaPreviewHandler.ReadArtwork(path));
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData("image.PNG", typeof(ImagePreviewHandler))]
    [InlineData("vector.SvG", typeof(SvgPreviewHandler))]
    [InlineData("README", typeof(TextPreviewHandler))]
    [InlineData("notes.TXT", typeof(TextPreviewHandler))]
    [InlineData("archive.bin", typeof(FilePreviewHandler))]
    public void RoutesFilesByExtension(string name, Type expected)
    {
        IPreviewHandler[] handlers = [new DirectoryPreviewHandler(), new ImagePreviewHandler(),
            new SvgPreviewHandler(), new TextPreviewHandler(), new FilePreviewHandler()];
        var context = new PreviewContext(name, 0, default, default);
        Assert.IsType(expected, Array.Find(handlers, h => h.CanHandle(context)));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"\\server\share\")]
    public void RootNameUsesFullPath(string path)
    {
        Assert.Equal(path, new PreviewContext(path, null, default, default).Name);
    }

    [Theory]
    [InlineData(1200)]
    [InlineData(1201)]
    [InlineData(65001)]
    [InlineData(932)]
    public void ResolvesDetectedCodePagesWithStrictFallbacks(int codePage)
    {
        var encoding = TextPreviewHandler.GetDetectedEncoding(codePage);
        Assert.Equal(codePage, encoding.CodePage);
        Assert.Equal(EncoderFallback.ExceptionFallback, encoding.EncoderFallback);
        Assert.Equal(DecoderFallback.ExceptionFallback, encoding.DecoderFallback);
    }

    [Theory]
    [InlineData(1200, "WinQuickLook text preview without a byte order mark.")]
    [InlineData(1200, "WinQuickLook text preview without a byte order mark. 日本語")]
    [InlineData(1201, "WinQuickLook text preview without a byte order mark. 日本語")]
    public void DetectsUtf16WithoutBom(int codePage, string text)
    {
        var encoding = Encoding.GetEncoding(codePage);
        var result = TextPreviewHandler.DecodeText(encoding.GetBytes(text), false);
        Assert.Equal(text, result.Text);
        Assert.Equal(encoding.WebName.ToUpperInvariant(), result.EncodingName);
    }

    [Fact]
    public void DetectsWesternTextWithoutBom()
    {
        var result = TextPreviewHandler.DecodeText([99, 97, 102, 0xe9, 13, 10], false);
        Assert.Equal("café\r\n", result.Text);
    }

    [Fact]
    public void CountsOnlyTheImmediateChildren()
    {
        var child = _directory.CreateSubdirectory("images.png");
        File.WriteAllText(Path.Combine(child.FullName, "nested.txt"), "nested");
        File.WriteAllText(Path.Combine(_directory.FullName, "sample.txt"), "test");

        var context = PreviewContext.Read(child.FullName);
        Assert.True(new DirectoryPreviewHandler().CanHandle(context));
        Assert.False(new ImagePreviewHandler().CanHandle(context));
        Assert.Equal(2, DirectoryPreviewHandler.CountItems(_directory.FullName, TestContext.Current.CancellationToken));
        Assert.Throws<OperationCanceledException>(() => DirectoryPreviewHandler.CountItems(_directory.FullName, new CancellationToken(true)));
    }

    [Theory]
    [InlineData(65001)]
    [InlineData(1200)]
    [InlineData(1201)]
    [InlineData(12000)]
    [InlineData(12001)]
    [InlineData(932)]
    public async Task DetectsTextEncodingAndReleasesFile(int codePage)
    {
        const string content = "日本語のファイル\r\nWinQuickLook";
        var path = Path.Combine(_directory.FullName, "test.txt");
        var encoding = codePage == 932 ? CodePagesEncodingProvider.Instance.GetEncoding(932)! : Encoding.GetEncoding(codePage);
        File.WriteAllText(path, content, encoding);

        var result = await TextPreviewHandler.ReadAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(content, result.Text);
        Assert.False(result.Truncated);
        using var locked = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public async Task LeavesOutIncompleteMultibyteCharacterAtPreviewBoundary()
    {
        var path = Path.Combine(_directory.FullName, "large.txt");
        var prefix = new string('x', TextPreviewHandler.MaxBytes - 1);
        File.WriteAllText(path, prefix + "日本語");

        var result = await TextPreviewHandler.ReadAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(prefix, result.Text);
        Assert.True(result.Truncated);
    }

    [Fact]
    public async Task BinaryDataDoesNotBecomeText()
    {
        var path = Path.Combine(_directory.FullName, "binary.txt");
        File.WriteAllBytes(path, [0, 1, 2, 3]);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            TextPreviewHandler.ReadAsync(path, TestContext.Current.CancellationToken));
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
