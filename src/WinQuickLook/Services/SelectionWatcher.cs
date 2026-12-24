using System;

using Microsoft.UI.Dispatching;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace WinQuickLook.Services;

// Listen only to the Explorer process that opened the preview. Query its active
// view after selection changes settle, outside the WinEvent callback.
internal sealed class SelectionWatcher : IDisposable
{
    private readonly WINEVENTPROC _callback;
    private readonly UnhookWinEventSafeHandle? _hook;
    private readonly UnhookWinEventSafeHandle _foreground;
    private readonly DispatcherQueueTimer _timer;

    public SelectionWatcher(HWND source, Action refresh, Action updateZOrder)
    {
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        // Group closely spaced key repeats while keeping individual steps responsive.
        _timer.Interval = TimeSpan.FromMilliseconds(40);
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => refresh();

        _callback = (_, eventId, _, _, _, _, _) =>
        {
            if (eventId == PInvoke.EVENT_SYSTEM_FOREGROUND)
            {
                updateZOrder();
            }
            else if (PInvoke.GetForegroundWindow() == source)
            {
                _timer.Start();
            }
        };

        _foreground = PInvoke.SetWinEventHook(PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND,
            null!, _callback, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT);

        if (PInvoke.GetWindowThreadProcessId(source, out var process) != 0 && process != 0)
        {
            // Explorer can move item focus without reporting the final selection event.
            _hook = PInvoke.SetWinEventHook(PInvoke.EVENT_OBJECT_FOCUS, PInvoke.EVENT_OBJECT_SELECTIONWITHIN,
                null!, _callback, process, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        }
    }

    public void Dispose()
    {
        _foreground.Dispose();
        _hook?.Dispose();
        _timer.Stop();
        GC.KeepAlive(_callback);
    }
}
