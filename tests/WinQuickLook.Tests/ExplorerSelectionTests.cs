using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Windows.Win32.Foundation;

using WinQuickLook.Shell;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class ExplorerSelectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheLatestSelectionAndPlaybackCheckRunAfterAStall(bool checkingPlayback)
    {
        var caller = Environment.CurrentManagedThreadId;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var reads = new List<(HWND Source, int Thread, ApartmentState Apartment)>();
        var applied = new List<string?>();
        var source = new HWND(1);
        await using var explorer = new ExplorerSelection(window =>
        {
            reads.Add((window, Environment.CurrentManagedThreadId, Thread.CurrentThread.GetApartmentState()));
            if (started.TrySetResult() && !release.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException();
            }

            return new ExplorerService.Selection("same.txt");
        });

        void Apply(ExplorerService.Selection? item) => applied.Add(item?.Path);
        void Play(string? path)
        {
            applied.Add("play " + path);
            finished.SetResult();
        }

        try
        {
            if (checkingPlayback)
            {
                explorer.CheckPlayback(source, Play);
            }
            else
            {
                explorer.Query(source, Apply);
            }

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            explorer.Query(new HWND(2), Apply);
            explorer.Query(source, Apply);
            if (!checkingPlayback)
            {
                explorer.CheckPlayback(source, applied.Add);
                explorer.CheckPlayback(source, Play);
            }

            Assert.Empty(applied);
        }
        finally
        {
            release.Set();
        }

        await finished.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(["same.txt", "play same.txt"], applied);
        Assert.Equal(3, reads.Count);
        Assert.NotEqual(caller, reads[0].Thread);
        Assert.All(reads, read => Assert.Equal((source, reads[0].Thread, ApartmentState.STA), read));
    }

    [Fact]
    public async Task ClosingDiscardsTheBlockedReadBeforeReopening()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reopened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var reads = 0;
        var applied = 0;
        await using var explorer = new ExplorerSelection(_ =>
        {
            reads++;
            started.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(10));
            return new ExplorerService.Selection("late.txt");
        });
        try
        {
            explorer.Query(new HWND(1), _ => applied++);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            explorer.Cancel();
            explorer.CheckPlayback(new HWND(1), _ => reopened.SetResult());
        }
        finally
        {
            release.Set();
        }

        await reopened.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, reads);
        Assert.Equal(0, applied);
    }
}
