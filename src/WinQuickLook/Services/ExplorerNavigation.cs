using System;

using Windows.Win32.Foundation;

using WinQuickLook.Shell;

namespace WinQuickLook.Services;

// Watch the target of Space immediately, but keep the current preview's
// owner until the new Explorer window returns a usable selection.
internal sealed class ExplorerNavigation(
    Action<HWND> watch,
    Func<HWND, bool> canHandle,
    Action<HWND, Action<ExplorerService.Selection?>> query,
    Action<string?, bool> apply)
{
    public HWND Source { get; private set; }
    public HWND PendingSpace { get; private set; }

    public void Space(HWND target)
    {
        PendingSpace = target;
        watch(target);
        query(target, selection => Complete(target, selection, toggle: true));
    }

    public bool ReturnToSource(HWND foreground)
    {
        if (Source.IsNull || foreground != Source || PendingSpace.IsNull || PendingSpace == Source)
        {
            return false;
        }

        PendingSpace = default;
        watch(Source);
        return true;
    }

    public bool Refresh()
    {
        var target = PendingSpace.IsNull ? Source : PendingSpace;
        if (target.IsNull || !canHandle(target))
        {
            return Reject();
        }

        // A selection change supersedes Space, even when it returns to the
        // displayed path. Only the original key press may toggle it closed.
        query(target, selection => Complete(target, selection, toggle: false));
        return true;
    }

    private void Complete(HWND target, ExplorerService.Selection? selection, bool toggle)
    {
        if (selection is not { } item || !canHandle(target) ||
            (item.Path is null && (toggle || target != Source)))
        {
            Reject();
            return;
        }

        PendingSpace = default;
        Source = target;
        apply(item.Path, toggle);
    }

    private bool Reject()
    {
        var restore = !PendingSpace.IsNull && PendingSpace != Source;
        PendingSpace = default;
        if (restore)
        {
            watch(Source);
            if (!Source.IsNull && canHandle(Source))
            {
                var source = Source;
                query(source, selection => Complete(source, selection, toggle: false));
                return true;
            }
        }

        return false;
    }

    public void Clear()
    {
        PendingSpace = default;
        Source = default;
        watch(default);
    }
}
