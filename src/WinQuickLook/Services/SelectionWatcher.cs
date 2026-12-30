using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Microsoft.UI.Dispatching;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace WinQuickLook.Services;

// Listen only to the Explorer process that opened the preview. Query its active
// view after selection changes settle, outside the WinEvent callback.
internal sealed class SelectionWatcher : IDisposable
{
    // Out-of-context events are delivered to the installing UI thread.
    [ThreadStatic]
    private static SelectionWatcher? t_current;

    private readonly HWND _source;
    private readonly Action _deferRefresh;
    private readonly Action _updateZOrder;
    private readonly UnhookWinEventSafeHandle? _hook;
    private readonly UnhookWinEventSafeHandle _foreground;
    private readonly DispatcherQueueTimer _timer;

    public unsafe SelectionWatcher(HWND source, Action deferRefresh, Action refresh, Action updateZOrder)
    {
        _source = source;
        _deferRefresh = deferRefresh;
        _updateZOrder = updateZOrder;
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        // Group closely spaced key repeats while keeping individual steps responsive.
        _timer.Interval = TimeSpan.FromMilliseconds(40);
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) =>
        {
            if (t_current == this)
            {
                refresh();
            }
        };

        _foreground = PInvoke.SetWinEventHook(PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND,
            null!, &OnEvent, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT);

        if (PInvoke.GetWindowThreadProcessId(source, out var process) != 0 && process != 0)
        {
            // Explorer can move item focus without reporting the final selection event.
            _hook = PInvoke.SetWinEventHook(PInvoke.EVENT_OBJECT_FOCUS, PInvoke.EVENT_OBJECT_SELECTIONWITHIN,
                null!, &OnEvent, process, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        }

        t_current = this;
    }

    public void ScheduleRefresh(HWND foreground)
    {
        if (foreground == _source)
        {
            _deferRefresh();
            _timer.Start();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnEvent(HWINEVENTHOOK hook, uint eventId, HWND window, int idObject, int idChild, uint thread, uint time)
    {
        if (t_current is not { } current)
        {
            return;
        }

        try
        {
            if ((nint)hook == current._foreground.DangerousGetHandle())
            {
                current._updateZOrder();
            }
            else if ((nint)hook == current._hook?.DangerousGetHandle())
            {
                current.ScheduleRefresh(PInvoke.GetForegroundWindow());
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    public void Dispose()
    {
        if (t_current == this)
        {
            t_current = null;
        }

        _foreground.Dispose();
        _hook?.Dispose();
        _timer.Stop();
    }
}
