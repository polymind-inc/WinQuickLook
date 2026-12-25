using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class TextFallbackTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private readonly TextPreviewHandler _fallback = new(fallback: true);

    [Theory]
    [InlineData("file.Unfamiliar", true)]
    [InlineData("data.CSV", true)]
    [InlineData("data.tsv", false)]
    [InlineData("LICENSE", false)]
    [InlineData("README.md", false)]
    public async Task ReadsTextOnlyOnceAndReleasesTheFile(string name, bool fallback)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllText(path, "日本語");
        var context = PreviewContext.Read(path);
        Assert.Equal(fallback, _fallback.CanHandle(context));
        Assert.NotEqual(fallback, new TextPreviewHandler().CanHandle(context));
        Assert.False(_fallback.CanHandle(context with { Size = null }));

        var service = new PreviewService(new TextPreviewHandler(), _fallback);
        await service.ShowAsync(path);
        Assert.Equal("UTF-8", service.Session?.Detail);
        await service.CloseAsync();
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData("link.Url")]
    [InlineData("shortcut.LNK")]
    [InlineData("app.exe")]
    [InlineData("library.DLL")]
    [InlineData("index.html")]
    public void RejectsActiveContent(string path)
    {
        Assert.False(_fallback.CanHandle(new PreviewContext(path, 1, default, default)));
    }

    [Fact]
    public async Task BinaryAndCancelledReadsReleaseTheFile()
    {
        var path = Path.Combine(_folder.FullName, "sample.unknown");
        File.WriteAllBytes(path, [0, 1, 2, 3]);
        var context = PreviewContext.Read(path);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _fallback.CreateAsync(context, TestContext.Current.CancellationToken).AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _fallback.CreateAsync(context, new CancellationToken(true)).AsTask());
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
