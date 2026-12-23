using System;
using System.IO;

using WinQuickLook.Preview;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class HtmlAssetsTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("WinQuickLook-");
    private readonly HtmlAssets _assets;

    public HtmlAssetsTests()
    {
        var folder = _root.CreateSubdirectory("page");
        _assets = new HtmlAssets(folder.FullName);
        File.WriteAllText(Path.Combine(folder.FullName, "style.css"), "body {}");
        File.WriteAllText(Path.Combine(folder.FullName, "hidden.txt"), "private");
        File.WriteAllText(Path.Combine(_root.FullName, "outside.png"), "outside");
        File.WriteAllBytes(Path.Combine(folder.CreateSubdirectory("img").FullName, "a b.PNG"), [1, 2]);
    }

    [Fact]
    public void ServesRelativeStylesAndNestedImages()
    {
        var css = _assets.Read(new Uri(_assets.BaseUri, "style.css?v=1").AbsoluteUri, true);
        Assert.Equal("text/css", css?.Mime);
        var image = _assets.Read(new Uri(_assets.BaseUri, "img/a%20b.PNG").AbsoluteUri, false);
        Assert.Equal("image/png", image?.Mime);
        Assert.Equal(new byte[] { 1, 2 }, image?.Bytes);
    }

    [Theory]
    [InlineData("../outside.png")]
    [InlineData("%2e%2e%5coutside.png")]
    [InlineData("..%2foutside.png")]
    [InlineData("file:///C:/outside.png")]
    [InlineData("https://example.org/image.png")]
    [InlineData("hidden.txt")]
    [InlineData("style.css")]
    [InlineData("img/a%20b.PNG%3Astream.png")]
    public void RejectsUnapprovedImages(string path)
    {
        Assert.Null(_assets.Read(new Uri(_assets.BaseUri, path).AbsoluteUri, false));
    }

    [Theory]
    [InlineData("style.css", true)]
    [InlineData("img/a b.PNG", false)]
    public void ReadsAssetsWhileAnEditorHasWriteAccess(string relativePath, bool stylesheet)
    {
        var path = Path.Combine(_root.FullName, "page", relativePath);
        using var editor = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        var asset = _assets.Read(new Uri(_assets.BaseUri, relativePath).AbsoluteUri, stylesheet);

        Assert.NotNull(asset);
        Assert.Equal(editor.Length, asset.Value.Bytes.LongLength);
    }

    [Fact]
    public void RejectsOtherPreviewOriginsAndOversizedFiles()
    {
        var other = new HtmlAssets(_root.FullName);
        Assert.Null(_assets.Read(new Uri(other.BaseUri, "style.css").AbsoluteUri, true));
        using (var file = File.Create(Path.Combine(_root.FullName, "page", "large.png")))
        {
            file.SetLength(9 * 1024 * 1024);
        }

        Assert.Null(_assets.Read(new Uri(_assets.BaseUri, "large.png").AbsoluteUri, false));
    }

    public void Dispose() => _root.Delete(true);
}
