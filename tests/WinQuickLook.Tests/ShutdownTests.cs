using System;
using System.Threading.Tasks;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class ShutdownTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExitsEvenWhenKeyboardOrPreviewCleanupNeverCompletes(bool stalledKeyboard)
    {
        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closes = 0;
        var exits = 0;
        ValueTask Close()
        {
            closes++;
            return stalledKeyboard ? ValueTask.CompletedTask : new ValueTask(stalled.Task);
        }

        await App.ExitAsync(stalledKeyboard ? stalled.Task : Task.CompletedTask, Close, () => exits++, TimeSpan.Zero)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(stalled.Task.IsCompleted);
        Assert.Equal(1, closes);
        Assert.Equal(1, exits);
    }

    [Fact]
    public async Task StartsPreviewCleanupWhileTheKeyboardHookIsStopping()
    {
        var keyboard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var preview = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exits = 0;
        var closing = false;
        var shutdown = App.ExitAsync(keyboard.Task, () =>
        {
            closing = true;
            return new ValueTask(preview.Task);
        }, () => exits++, TimeSpan.FromSeconds(10));

        Assert.True(closing);
        preview.SetResult();
        Assert.False(shutdown.IsCompleted);
        keyboard.SetResult();
        await shutdown.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(1, exits);
    }

    [Fact]
    public async Task ExitsEvenWhenCleanupThrows()
    {
        var exits = 0;
        await App.ExitAsync(Task.CompletedTask, () => throw new InvalidOperationException(), () => exits++, TimeSpan.FromSeconds(1));
        Assert.Equal(1, exits);
    }
}
