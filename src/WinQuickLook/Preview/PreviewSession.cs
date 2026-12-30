using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor.Core;

namespace WinQuickLook.Preview;

// Text has been wrapped at its width, so its height is wrong in a narrower window.
internal enum PreviewSizeKind { Window, Text, Image, Video, Document, AspectRatio }

internal readonly record struct PreviewSize(double Width, double Height, PreviewSizeKind Kind = PreviewSizeKind.Window)
{
    public static PreviewSize Summary => new(520, 340);
    // A summary below a warning.
    public static PreviewSize Warning => new(520, 400);
    public static PreviewSize Audio => new(520, 540);
}

// A handler lost its backing resource before it could return a session.
internal sealed class PreviewInvalidatedException(Exception cause) : Exception("Preview unavailable.", cause);

internal sealed class PreviewSession(PreviewContext context, Func<Element> render, Func<ValueTask>? cleanup = null) : IAsyncDisposable
{
    private Func<ValueTask>? _cleanup = cleanup;
    private TaskCompletionSource? _detached;

    public PreviewContext Context { get; } = context;

    public bool IsInvalidated { get; private set; }

    public event Action? Invalidated;

    public void Invalidate()
    {
        if (!IsInvalidated)
        {
            IsInvalidated = true;
            Invalidated?.Invoke();
            Invalidated = null;
        }
    }

    // Selecting A again before B loads must not reuse A's disposed XamlHost.
    public string RenderKey { get; } = Guid.NewGuid().ToString("N");

    private string? _visualKey;
    public string VisualKey => _visualKey ?? RenderKey;

    public bool IsAttached => _detached is { Task.IsCompleted: false };

    public PreviewTransition? Transition { get; set; }

    // Reactor keeps the attachment alive across an in-place update. Only its
    // final owner waits for the original effect's cleanup and releases the view.
    public void TransferVisualTo(PreviewSession next)
    {
        next._visualKey = VisualKey;
        next._detached = _detached;
        next._cleanup = _cleanup;
        _detached = null;
        _cleanup = null;
    }

    // PlaybackStateChanged can cancel the pending start from a media worker.
    private Action? _startPlayback;
    public Action? StartPlayback { get => Volatile.Read(ref _startPlayback); init => _startPlayback = value; }

    public void CancelAutoPlay() => Interlocked.Exchange(ref _startPlayback, null);

    public void TryAutoPlay() => Interlocked.Exchange(ref _startPlayback, null)?.Invoke();

    // Return a continuation only if playback was interrupted by a selection change.
    public Func<Action?>? SuspendPlayback { get; init; }

    public string Glyph { get; init; } = context.IsDirectory ? "\uE8B7" : "\uE7C3";

    public string? Detail { get; set; }

    public event Action? Updated;

    public void Refresh() => Updated?.Invoke();

    public PreviewSize? PreferredSize { get; init; }

    public Func<RenderContext, Element>? Commands { get; init; }

    public Element Render() => render();

    // Only a session that reached the visual tree needs to wait for a later commit.
    public Action Attach()
    {
        var detached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _detached = detached;
        return () => detached.TrySetResult();
    }

    public async ValueTask DisposeAsync()
    {
        Updated = null;
        Invalidated = null;
        if (Interlocked.Exchange(ref _cleanup, null) is not { } release)
        {
            return;
        }

        if (_detached is { } detached)
        {
            await detached.Task;
        }

        await release();
    }
}
