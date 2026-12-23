using System;
using System.Threading.Tasks;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class ShutdownTests
{
    [Fact]
    public async Task ExitsEvenWhenCleanupNeverCompletes()
    {
        var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exits = 0;
        await App.ExitAsync(() => new ValueTask(cleanup.Task), () => exits++, TimeSpan.Zero)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(cleanup.Task.IsCompleted);
        Assert.Equal(1, exits);
    }

    [Fact]
    public async Task ExitsEvenWhenCleanupThrows()
    {
        var exits = 0;
        await App.ExitAsync(() => throw new InvalidOperationException(), () => exits++, TimeSpan.FromSeconds(1));
        Assert.Equal(1, exits);
    }
}
