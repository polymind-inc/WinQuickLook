using System;
using System.Threading;
using System.Threading.Tasks;

namespace WinQuickLook.Preview;

// A single in-place update. Once staging starts the old visual can no
// longer be restored, even if the underlying operation finishes late.
internal abstract class PreviewTransition(PreviewSession source)
{
    private readonly TaskCompletionSource _titleCommitted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public PreviewSession Source { get; } = source;
    public PreviewSession? PendingTitle { get; private set; }

    public void TitleCommitted(PreviewSession title)
    {
        if (title == PendingTitle)
        {
            _titleCommitted.TrySetResult();
        }
    }

    public async Task PrepareAsync(PreviewSession next, Action notify, CancellationToken request)
    {
        // Losing the visual must interrupt the script or title wait without
        // cancelling the selection's one attempt to recover with a fresh view.
        using var preparing = CancellationTokenSource.CreateLinkedTokenSource(request);
        var token = preparing.Token;
        Source.Invalidated += preparing.Cancel;
        try
        {
            await StageAsync(token);
            token.ThrowIfCancellationRequested();
            PendingTitle = next;
            notify();
            await _titleCommitted.Task.WaitAsync(TimeSpan.FromSeconds(1), token);
            token.ThrowIfCancellationRequested();
            await ApplyAsync(token);
        }
        finally
        {
            Source.Invalidated -= preparing.Cancel;
        }
    }

    protected abstract Task StageAsync(CancellationToken token);
    protected abstract Task ApplyAsync(CancellationToken token);
    public abstract void Commit(PreviewSession next);
    public abstract void Abort();
}
