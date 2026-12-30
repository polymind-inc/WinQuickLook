using System;
using System.Diagnostics;
using System.Threading.Tasks;

using Windows.Win32.Foundation;

using Selection = WinQuickLook.Shell.ExplorerService.Selection;

namespace WinQuickLook.Shell;

// Owned by the UI thread. Keep one Explorer STA independent of any third-party
// preview handler, and never build up a queue behind a blocked COM call.
internal sealed class ExplorerSelection(Func<HWND, Selection?> read) : IAsyncDisposable
{
    private sealed class Request(HWND source, Action<Selection?> apply)
    {
        public HWND Source { get; } = source;
        public Action<Selection?> Apply { get; } = apply;
    }

    private ShellDispatcher? _dispatcher;
    private Request? _selection;
    private Request? _playback;
    private bool _refreshPending;
    private bool _running;
    private bool _disposed;

    public void Query(HWND source, Action<Selection?> apply)
    {
        if (!_disposed)
        {
            _refreshPending = false;
            _selection = new Request(source, apply);
            _ = RunAsync();
        }
    }

    // Invalidate captured results immediately, including during the debounce
    // interval. Keep the playback callback for a fresh read once it settles.
    public void DeferRefresh()
    {
        if (_refreshPending)
        {
            return;
        }

        _refreshPending = true;
        _selection = null;
        if (_running && _playback is { } pending)
        {
            _playback = new Request(pending.Source, pending.Apply);
        }
    }

    public void ResumePlaybackCheck()
    {
        _refreshPending = false;
        _ = RunAsync();
    }

    // A playback check can run after focus moves to the preview. It must
    // never replace a pending Space or selection change.
    public void CheckPlayback(HWND source, Action<string?> play)
    {
        if (!_disposed)
        {
            _playback = new Request(source, selection => play(selection?.Path));
            _ = RunAsync();
        }
    }

    public void Cancel()
    {
        _refreshPending = false;
        _selection = null;
        _playback = null;
    }

    private async Task RunAsync()
    {
        if (_running)
        {
            return;
        }

        _running = true;
        try
        {
            while (!_refreshPending && (_selection ?? _playback) is { } request)
            {
                Selection? result = null;
                try
                {
                    _dispatcher ??= new ShellDispatcher();
                    await _dispatcher.InvokeAsync(() => result = read(request.Source));
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                }

                // Even the same HWND and path can belong to a new preview.
                if (request == _selection)
                {
                    _selection = null;
                }
                else if (request == _playback && _selection is null)
                {
                    _playback = null;
                }
                else
                {
                    // A selection change during a playback check takes
                    // precedence. Recheck playback only after it settles.
                    continue;
                }

                try
                {
                    request.Apply(result);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                }
            }
        }
        finally
        {
            _running = false;
        }
    }

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        Cancel();
        return _dispatcher?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
