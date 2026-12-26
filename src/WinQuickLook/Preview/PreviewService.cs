using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace WinQuickLook.Preview;

// All transitions run on the UI thread. Only the latest request may publish a session.
internal sealed class PreviewService(params IPreviewHandler[] handlers) : INotifyPropertyChanged
{
    private CancellationTokenSource? _pending;
    private Action? _startPlayback;
    private Action? _resumePlayback;
    private long _displayVersion;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string? SelectedPath { get; private set; }

    public PreviewSession? Session { get; private set; }

    public bool Failed { get; private set; }

    public bool IsLoading => _pending is not null;

    // A queued reveal (including a slow-load indicator) belongs to one notification,
    // even when the same path is closed and reopened before the dispatcher runs.
    public Action CreateDisplayCallback(Func<bool> ensureVisible, Func<string?> getSourceSelection)
    {
        var version = _displayVersion;
        return () =>
        {
            if (version != _displayVersion || SelectedPath is null || !ensureVisible() ||
                version != _displayVersion || IsLoading || _startPlayback is not { } start)
            {
                return;
            }

            // Explorer may have moved on before the selection debounce timer fires.
            if (getSourceSelection() != SelectedPath || version != _displayVersion)
            {
                return;
            }

            _startPlayback = null;
            try
            {
                start();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        };
    }

    public Task FollowSelectionAsync(string? path)
    {
        if (path == SelectedPath)
        {
            // A quick A → B → A can settle on A after the first callback skipped playback.
            if (!IsLoading && _startPlayback is not null)
            {
                NotifyChanged();
            }

            return Task.CompletedTask;
        }

        // A quick reversal can return to the still visible file before its replacement loads.
        if (path is null || (_pending is not null && Session?.Context.Path == path && Session.CodeView?.Failed != true))
        {
            var pending = _pending;
            _pending = null;
            SelectedPath = Session?.Context.Path;
            Failed = false;
            var resume = _resumePlayback;
            _resumePlayback = null;
            if (path is null)
            {
                _startPlayback = null;
            }

            Cancel(pending);
            if (path is not null)
            {
                try
                {
                    resume?.Invoke();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                }
            }

            NotifyChanged();
            return Task.CompletedTask;
        }

        return ShowAsync(path);
    }

    public async Task ShowAsync(string path)
    {
        using var request = new CancellationTokenSource();
        var token = request.Token;
        var pending = _pending;
        _displayVersion++;
        _pending = request;
        SelectedPath = path;
        Failed = false;
        Cancel(pending);

        // Keep the current visual tree intact for fast loads and rapid selections.
        _ = NotifyIfSlowAsync(request);
        try
        {
            // A → B → C can still return to A. Capture its state only once.
            if (pending is null)
            {
                _resumePlayback = Session?.SuspendPlayback?.Invoke();
            }
        }
        catch (Exception ex)
        {
            // A failed media player must not prevent the next preview from opening.
            Debug.WriteLine(ex);
        }

        PreviewSession? next = null;
        try
        {
            var context = await Task.Run(() => PreviewContext.Read(path), token);

            foreach (var handler in handlers)
            {
                token.ThrowIfCancellationRequested();

                try
                {
                    if (handler.CanHandle(context))
                    {
                        next = await handler.CreateAsync(context, token);
                        break;
                    }
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    Debug.WriteLine(ex);
                }
            }
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                Debug.WriteLine(ex);
            }
        }

        // Native decoders can complete after cancellation, even for a reopened path.
        if (!ReferenceEquals(_pending, request))
        {
            if (next is not null)
            {
                await ReleaseAsync(next);
            }

            return;
        }

        _pending = null;
        _resumePlayback = null;
        var previous = Session;
        Session = next;
        _startPlayback = next?.StartPlayback;
        Failed = next is null;
        // Only a committed selection may change a shared visual. A reversal
        // during preparation can still return to the unmodified previous file.
        var update = next?.OnPublish?.Invoke();
        NotifyChanged();

        if (update is not null)
        {
            try
            {
                await update;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                if (Session == next && !IsLoading && next?.CodeView?.Failed == true)
                {
                    // The failed control has disabled reuse. Retry through
                    // normal routing, including the plain text fallback.
                    await ShowAsync(path);
                }
            }
        }

        if (previous is not null)
        {
            await ReleaseAsync(previous);
        }
    }

    private async Task NotifyIfSlowAsync(CancellationTokenSource request)
    {
        await Task.Delay(180);
        if (ReferenceEquals(_pending, request))
        {
            NotifyChanged();
        }
    }

    public ValueTask CloseAsync()
    {
        var previous = Session;
        var pending = _pending;
        _pending = null;
        _resumePlayback = null;
        SelectedPath = null;
        Session = null;
        _startPlayback = null;
        Failed = false;
        Cancel(pending);
        NotifyChanged();

        return previous is null ? ValueTask.CompletedTask : ReleaseAsync(previous);
    }

    private static void Cancel(CancellationTokenSource? pending)
    {
        try
        {
            pending?.Cancel();
        }
        catch (AggregateException ex)
        {
            // A handler's cancellation callback must not block the next preview.
            Debug.WriteLine(ex);
        }
    }

    private static async ValueTask ReleaseAsync(PreviewSession session)
    {
        try
        {
            await session.DisposeAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private void NotifyChanged()
    {
        _displayVersion++;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
