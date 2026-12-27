using System;
using System.Threading.Tasks;

namespace WinQuickLook.Preview;

internal sealed class WebProcessFailedException(Exception? inner = null)
    : Exception("The preview process failed.", inner);

internal sealed class WebNavigation
{
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _started;
    private ulong? _id;

    public Task<bool> Ready => _ready.Task;

    public bool Failed { get; private set; }
    public Action? Recover { get; set; }

    public void ProcessFailed()
    {
        if (Failed)
        {
            return;
        }

        Failed = true;
        // A dead renderer may never send NavigationCompleted.
        _ready.TrySetResult(false);
        Recover?.Invoke();
    }

    public bool Start(ulong id, string uri)
    {
        if (_started)
        {
            return false;
        }

        _started = true;
        if (uri != "about:blank" && !uri.StartsWith("data:text/html", StringComparison.Ordinal))
        {
            return false;
        }

        _id = id;
        return true;
    }

    public void Complete(ulong id, bool success)
    {
        if (id == _id)
        {
            _ready.TrySetResult(success);
        }
    }
}
