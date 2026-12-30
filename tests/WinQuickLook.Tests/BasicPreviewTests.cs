using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Windows.Storage.Streams;

using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;
using WinQuickLook.Shell;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class BasicPreviewTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("WinQuickLook-");

    [Fact]
    public async Task OpensAndInspectsSvgOffTheCallingStaAndRewindsTheSharedFile()
    {
        var path = Path.Combine(_directory.FullName, "image.svg");
        var renamed = Path.Combine(_directory.FullName, "renamed.svg");
        File.WriteAllText(path, "<svg width='16' height='24'/>");
        var context = PreviewContext.Read(path);
        var token = TestContext.Current.CancellationToken;
        await using var dispatcher = new ShellDispatcher();
        Task<IRandomAccessStream>? opening = null;
        PreviewSize? size = null;
        await dispatcher.InvokeAsync(() =>
        {
            var caller = Environment.CurrentManagedThreadId;
            opening = context.OpenRandomAccessAsync(token, stream =>
            {
                Assert.NotEqual(caller, Environment.CurrentManagedThreadId);
                size = SvgPreviewHandler.ReadSize(stream);
            });
        });

        using (var input = await opening!)
        {
            Assert.Equal(new PreviewSize(16, 24, PreviewSizeKind.Document), size);
            Assert.Equal(0UL, input.Position);
            File.Move(path, renamed);
            using var writer = File.Open(renamed, FileMode.Open, FileAccess.Write, FileShare.Read);
        }

        using var exclusive = File.Open(renamed, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public async Task RejectedImageHeaderReleasesTheFile()
    {
        var path = Path.Combine(_directory.FullName, "sample.unknown");
        File.WriteAllText(path, "ordinary text");
        var context = PreviewContext.Read(path);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ImagePreviewHandler(probe: true).CreateAsync(context, TestContext.Current.CancellationToken).AsTask());
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public async Task QueuedOpenCanBeCancelledWhileBothWorkersAreBlocked()
    {
        var path = Path.Combine(_directory.FullName, "blocked.svg");
        File.WriteAllText(path, "<svg/>");
        var context = PreviewContext.Read(path);
        using var release = new ManualResetEventSlim();
        using var workers = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        void Block(Stream stream)
        {
            if (Interlocked.Increment(ref count) == 2)
            {
                started.SetResult();
            }

            release.Wait(TimeSpan.FromSeconds(10));
        }

        var first = context.OpenRandomAccessAsync(workers.Token, Block);
        var second = context.OpenRandomAccessAsync(workers.Token, Block);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            workers.Cancel();
            using var waiting = new CancellationTokenSource();
            var queued = context.OpenRandomAccessAsync(waiting.Token, Block);
            waiting.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                queued.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.Equal(2, count);
        }
        finally
        {
            workers.Cancel();
            release.Set();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        }

        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public async Task CancellationDuringHeaderReadReleasesTheFile()
    {
        var path = Path.Combine(_directory.FullName, "sample.svg");
        File.WriteAllText(path, "<svg/>");
        var context = PreviewContext.Read(path);
        using var source = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            context.OpenRandomAccessAsync(source.Token, _ => source.Cancel()));
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public async Task CancelledPdfDoesNotOpenTheFile()
    {
        var context = new PreviewContext(Path.Combine(_directory.FullName, "missing.pdf"), 1, default, default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new PdfPreviewHandler().CreateAsync(context, new CancellationToken(true)).AsTask());
    }

    [Fact]
    public void IncludesOnlyAvailableAudioTagsAndPreservesLongAlbumNames()
    {
        var album = new string('A', 500);
        Assert.Equal(["Artist", album], MediaPreviewHandler.AudioSubtitles("Artist", album));
        Assert.Equal(["Artist"], MediaPreviewHandler.AudioSubtitles("Artist", " "));
        Assert.Equal(["Audio"], MediaPreviewHandler.AudioSubtitles("Audio", null));
    }

    [Theory]
    [InlineData(1024, 32768, 0, 512)]
    [InlineData(32768, 1024, 512, 0)]
    [InlineData(1024, 1024, 512, 0)]
    [InlineData(512, 512, 0, 0)]
    [InlineData(128, 256, 0, 0)]
    public void LimitsArtworkDecodeToLongerSideWithoutUpscaling(int width, int height, int expectedWidth, int expectedHeight)
    {
        Assert.Equal((expectedWidth, expectedHeight), ImagePreviewHandler.DecodeSize((uint)width, (uint)height, 512));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public void ReadsEmbeddedFrontCoverWhileSharedAndReleasesFile(int version, bool wave)
    {
        var path = Path.Combine(_directory.FullName, wave ? "track.wav" : "track.mp3");
        byte[] back = [.. "APIC"u8, 0, 0, 0, 16, 0, 0, 0, .. "image/png"u8, 0, 4, 0, 4, 5, 6];
        byte[] front = [.. "APIC"u8, 0, 0, 0, 17, 0, 0, 1, .. "image/png"u8, 0, 3, 0, 0, 1, 2, 3];
        byte[] tag = [.. "ID3"u8, (byte)version, 0, 0, 0, 0, 0, (byte)(back.Length + front.Length), .. back, .. front];
        if (wave)
        {
            tag = [.. "RIFF"u8, 14, 0, 0, 0, .. "WAVEdata"u8, 1, 0, 0, 0, 0, 0,
                .. "id3 "u8, (byte)tag.Length, 0, 0, 0, .. tag];
        }

        File.WriteAllBytes(path, tag);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            var art = AlbumArtwork.Read(path, TestContext.Current.CancellationToken);
            Assert.Equal(new byte[] { 1, 2, 3 }, art.AsSpan().ToArray());
        }

        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void RejectsOversizedTruncatedAndCancelledTags()
    {
        var path = Path.Combine(_directory.FullName, "track.mp3");
        File.WriteAllBytes(path, [.. "ID3"u8, 4, 0, 0, 5, 0, 0, 0, 0, 0]);
        using (var file = File.OpenWrite(path))
        {
            file.SetLength(11 * 1024 * 1024);
        }

        Assert.Empty(AlbumArtwork.Read(path, TestContext.Current.CancellationToken).AsSpan().ToArray());
        File.WriteAllBytes(path, [.. "ID3"u8, 4, 0, 0, 0, 0, 0, 52, 0, 0]);
        Assert.Empty(AlbumArtwork.Read(path, TestContext.Current.CancellationToken).AsSpan().ToArray());
        Assert.Throws<OperationCanceledException>(() => AlbumArtwork.Read(path, new CancellationToken(true)));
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
    public async Task ListsAndCountsOnlyTheImmediateChildren()
    {
        var child = _directory.CreateSubdirectory("images.png");
        File.WriteAllText(Path.Combine(child.FullName, "nested.txt"), "nested");
        File.WriteAllText(Path.Combine(_directory.FullName, "sample.txt"), "test");

        var context = PreviewContext.Read(child.FullName);
        Assert.True(new DirectoryPreviewHandler().CanHandle(context));
        Assert.False(new ImagePreviewHandler().CanHandle(context));
        var listing = await DirectoryListing.ReadAsync(_directory.FullName, TestContext.Current.CancellationToken);
        Assert.Equal(2, await listing.Count);
        Assert.Equal(
            [new ListingItem("images.png", "images.png", true, null), new ListingItem("sample.txt", "sample.txt", false, new FileInfo(Path.Combine(_directory.FullName, "sample.txt")).Length)],
            listing.Items);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DirectoryListing.ReadAsync(_directory.FullName, new CancellationToken(true)));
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

    [Theory]
    [InlineData("binary.txt")]
    [InlineData("binary.map")]
    [InlineData("binary.ASPX")]
    [InlineData("binary.psd1")]
    [InlineData(".gitignore")]
    public async Task BinaryDataDoesNotBecomeText(string name)
    {
        var path = Path.Combine(_directory.FullName, name);
        File.WriteAllBytes(path, [0, 1, 2, 3]);

        var context = PreviewContext.Read(path);
        var documents = new DocumentPreviewHandler(new());
        if (documents.CanHandle(context))
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                documents.CreateAsync(context, TestContext.Current.CancellationToken).AsTask());
        }

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new TextPreviewHandler().CreateAsync(context, TestContext.Current.CancellationToken).AsTask());
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
