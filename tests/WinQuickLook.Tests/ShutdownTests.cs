using System;
using System.Threading.Tasks;

using WinQuickLook.Components;
using WinQuickLook.Services;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class ShutdownTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExitWaitsForUnpublishedWebViewsWithinTheShutdownDeadline(bool timeout)
    {
        var window = new WindowService();
        var slots = window.Documents.WebHost.Slots;
        var token = TestContext.Current.CancellationToken;
        Assert.True(await slots.WaitAsync(0, token));
        var initialized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = false;
        var exited = false;
        var closedAtExit = false;

        // A selection change can cancel a load before it publishes a session.
        await window.CloseAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), token);
        var exit = App.ExitAsync(window.ShutdownAsync, () =>
        {
            closedAtExit = closed;
            exited = true;
        }, timeout ? TimeSpan.Zero : TimeSpan.FromSeconds(5));

        Assert.Equal(timeout, exited);
        // Even cleanup scheduled after exit starts must be included.
        var cleanup = WebPreview.CloseAfterInitializationAsync(initialized.Task, () => closed = true, slots);
        Assert.False(closed);
        initialized.SetResult();
        await Task.WhenAll(exit, cleanup).WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.True(exited);
        Assert.Equal(!timeout, closedAtExit);
    }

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
