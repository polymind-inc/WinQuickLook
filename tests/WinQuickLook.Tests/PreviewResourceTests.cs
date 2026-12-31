using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;

using WinQuickLook.Components;
using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class PreviewResourceTests
{
    [Fact]
    public void ZoomViewersShareLayoutButKeepTheirOwnContent()
    {
        var first = Factories.Empty().WithKey("first");
        var second = Factories.Empty().WithKey("second");
        var a = PreviewHost.ZoomViewer(first);
        var b = PreviewHost.ZoomViewer(second);

        Assert.Same(first, a.Child);
        Assert.Same(second, b.Child);
        Assert.NotNull(a.Modifiers);
        Assert.Same(a.Modifiers, b.Modifiers);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(513)]
    [InlineData(TextPreviewHandler.MaxBytes)]
    [InlineData(TextPreviewHandler.MaxBytes + 1)]
    public async Task PooledReadRespectsFileAndPreviewBoundaries(int size)
    {
        var path = Path.GetTempFileName();
        try
        {
            var token = TestContext.Current.CancellationToken;
            File.WriteAllText(path, new string('a', size));
            var result = await TextPreviewHandler.ReadAsync(path, token);
            Assert.Equal(new string('a', Math.Min(size, TextPreviewHandler.MaxBytes)), result.Text);
            Assert.Equal(size > TextPreviewHandler.MaxBytes, result.Truncated);

            File.WriteAllText(path, "海");
            Assert.Equal("海", (await TextPreviewHandler.ReadAsync(path, token)).Text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(65001)]
    [InlineData(1200)]
    [InlineData(1201)]
    [InlineData(12000)]
    [InlineData(12001)]
    [InlineData(932)]
    public void PartialPreviewDropsIncompleteTrailingCharacter(int codePage)
    {
        var encoding = codePage == 932 ? CodePagesEncodingProvider.Instance.GetEncoding(932)! : Encoding.GetEncoding(codePage);
        byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes("日本語")];
        var result = TextPreviewHandler.DecodeText(bytes.AsSpan(0, bytes.Length - 1), true);
        Assert.Equal("日本", result.Text);
    }

    [Fact]
    public void LargeUtf8PreviewAvoidsAnIntermediateCharacterArray()
    {
        var bytes = new byte[TextPreviewHandler.MaxBytes];
        Array.Fill(bytes, (byte)'x');
        _ = TextPreviewHandler.DecodeText(bytes, true);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = TextPreviewHandler.DecodeText(bytes, true);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(bytes.Length, result.Text.Length);
        // Allow the returned UTF-16 string plus decoder and runtime bookkeeping.
        Assert.True(allocated < bytes.Length * sizeof(char) + 16384, $"Allocated {allocated:N0} bytes.");
    }

    [Fact]
    public async Task CancelledAndInvalidReadsReleaseFile()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, [0, 1, 2]);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                TextPreviewHandler.ReadAsync(path, new CancellationToken(true)));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                TextPreviewHandler.ReadAsync(path, TestContext.Current.CancellationToken));
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void UnknownExtensionFallsThroughWithoutCreatingAShellHost()
    {
        var context = new PreviewContext($"file.{Guid.NewGuid():N}", 1, default, default);
        Assert.False(new ShellPreviewHandler().CanHandle(context));
        Assert.True(new FilePreviewHandler().CanHandle(context));
    }
}
