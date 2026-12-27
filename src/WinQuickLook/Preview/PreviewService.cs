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
    private bool _slow;
    private PreviewSession? _updating;
    private TaskCompletionSource? _titleReady;
    private Action? _startPlayback;
    private Action? _resumePlayback;
    private long _displayVersion;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string? SelectedPath { get; private set; }

    public PreviewSession? Session
    {
        get;
        private set
        {
            // Old visuals may outlive their session until Reactor detaches them.
            if (field?.Navigation is { } navigation)
            {
                navigation.Recover = null;
            }

            field = value;
        }
    }

    public PreviewSession? PendingTitle => _titleReady is null ? null : _updating;

    public void TitleCommitted(PreviewSession session)
    {
        if (PendingTitle == session)
        {
            _titleReady?.TrySetResult();
        }
    }

    public bool Failed { get; private set; }

    public bool IsLoading => _pending is not null;

    // Keep a slow-load indication through consecutive requests until one settles.
    public bool IsSlowLoading => IsLoading && _slow;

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
        if (path == SelectedPath && (IsLoading || Session?.Invalidated != true))
        {
            // A quick A → B → A can settle on A after the first callback skipped playback.
            if (!IsLoading && _startPlayback is not null)
            {
                NotifyChanged();
            }

            return Task.CompletedTask;
        }

        // Once a script has been dispatched the original document is no
        // longer safe to restore, even if the selection returns to its path.
        if (path is null && (_updating is not null || Session?.Invalidated == true))
        {
            return CloseAsync().AsTask();
        }

        if (path is null || (_pending is not null && _updating is null &&
            Session?.Context.Path == path && !Session.Invalidated))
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

    public Task ShowAsync(string path) => ShowAsync(path, retry: false);

    private async Task ShowAsync(string path, bool retry, IPreviewHandler? skip = null)
    {
        using var request = new CancellationTokenSource();
        var token = request.Token;
        var pending = _pending;
        _displayVersion++;
        if (pending is null)
        {
            _slow = false;
        }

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
        IPreviewHandler? selectedHandler = null;
        try
        {
            var context = await Task.Run(() => PreviewContext.Read(path), token);

            foreach (var handler in handlers)
            {
                token.ThrowIfCancellationRequested();

                try
                {
                    if (handler != skip && handler.CanHandle(context))
                    {
                        next = await handler.CreateAsync(context, token);
                        if (next.Navigation?.Failed == true)
                        {
                            await ReleaseAsync(next);
                            next = null;
                            throw new WebProcessFailedException();
                        }

                        selectedHandler = handler;
                        break;
                    }
                }
                catch (WebProcessFailedException) when (!retry && !token.IsCancellationRequested)
                {
                    await ShowAsync(path, retry: true);
                    return;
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

        if (next?.CodeView is { } view && next.TakePendingCode() is { } html)
        {
            var updated = await TryUpdateCodeAsync(next, view, html, token);
            if (!ReferenceEquals(_pending, request))
            {
                // The superseding request already discarded this session.
                return;
            }

            if (!updated || view.Failed)
            {
                // Starting a new request retires the failed host and retries
                // through normal routing, including the text fallback.
                await ShowAsync(path, retry: true);
                return;
            }

            _titleReady = null;
            _updating = null;
        }

        _pending = null;
        _resumePlayback = null;
        var previous = Session;
        Session = next;
        if (next?.Navigation is { } navigation)
        {
            // A second failure of the same preview must fall through to another
            // handler instead of starting an unbounded series of WebViews.
            navigation.Recover = () =>
            {
                if (!IsLoading && Session == next)
                {
                    _ = ShowAsync(path, retry: true, skip: retry ? selectedHandler : null);
                }
            };
        }

        _startPlayback = next?.StartPlayback;
        Failed = next is null;
        NotifyChanged();

        if (previous is not null)
        {
            await ReleaseAsync(previous);
        }
    }

    private async Task<bool> TryUpdateCodeAsync(PreviewSession next, CodeView view, string html, CancellationToken token)
    {
        // Keep the previous title and block Open until the DOM is ready.
        _updating = next;
        NotifyChanged();

        try
        {
            token.ThrowIfCancellationRequested();
            await view.StageAsync(next.Context.Name, html, token);
            token.ThrowIfCancellationRequested();

            // While the old body is masked, commit the new title before revealing its content.
            var ready = _titleReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
            NotifyChanged();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            token.ThrowIfCancellationRequested();
            await view.RevealAsync(token);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return false;
        }
    }

    private async Task NotifyIfSlowAsync(CancellationTokenSource request)
    {
        await Task.Delay(180);
        if (ReferenceEquals(_pending, request))
        {
            _slow = true;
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

    private void Cancel(CancellationTokenSource? pending)
    {
        if (_updating is { } update)
        {
            // ExecuteScriptAsync can still mutate the document after cancellation.
            // Hide it synchronously and release the unattached candidate now.
            // The mounted session owns the last reference until visual detach.
            _updating = null;
            _titleReady = null;
            try
            {
                update.CodeView?.Retire();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }

            _ = ReleaseAsync(update);
        }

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
