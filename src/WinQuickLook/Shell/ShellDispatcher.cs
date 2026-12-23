using System;
using System.Threading.Tasks;

using Windows.System;

namespace WinQuickLook.Shell;

// A Shell handler and all of its COM objects must share a pumped apartment.
internal sealed class ShellDispatcher : IAsyncDisposable
{
    private readonly DispatcherQueueController _controller = DispatcherQueueController.CreateOnDedicatedThread();

    public Task InvokeAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_controller.DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        }))
        {
            completion.SetException(new InvalidOperationException("Shell dispatcher unavailable."));
        }

        return completion.Task;
    }

    public async ValueTask DisposeAsync() => await _controller.ShutdownQueueAsync();
}
