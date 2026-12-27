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
    public static PreviewSize Audio => new(520, 540);
}

// A handler lost its backing resource before it could return a session.
internal sealed class PreviewInvalidatedException(Exception cause) : Exception("Preview unavailable.", cause);

// A prepared replacement may keep the current visual. Once staging starts,
// cancellation retires that visual even if the underlying operation finishes late.
internal interface IPreviewTransition
{
    PreviewSession Source { get; }

    Task StageAsync(CancellationToken token);
    Task ApplyAsync(CancellationToken token);
    void Commit(PreviewSession next);
    void Abort();
}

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

    public IPreviewTransition? Transition { get; set; }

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

    public Action? StartPlayback { get; init; }

    // Return a continuation only if playback was interrupted by a selection change.
    public Func<Action?>? SuspendPlayback { get; init; }

    public string Glyph { get; init; } = context.IsDirectory ? "\uE8B7" : "\uE7C3";

    public string? Detail { get; init; }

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
