using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Dispatching;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

using WinQuickLook.Shell;

namespace WinQuickLook.Services;

internal sealed class KeyboardHookService
{
    // WH_KEYBOARD_LL runs on the installing thread while it pumps messages.
    [ThreadStatic]
    private static KeyboardHookService? t_current;

    private readonly uint _threadId;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherQueue _dispatcher;
    private readonly WindowService _preview;
    private volatile bool _stopping;
    private bool _spaceDown;
    private bool _escapeDown;

    public KeyboardHookService(WindowService preview)
    {
        _preview = preview;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        var started = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => Run(started)) { IsBackground = true, Name = "WinQuickLook keyboard" };
        thread.Start();
        _threadId = started.Task.GetAwaiter().GetResult();
    }

    private unsafe void Run(TaskCompletionSource<uint> started)
    {
        t_current = this;

        try
        {
            PInvoke.PeekMessage(out _, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);

            using var module = PInvoke.GetModuleHandle((string)null!);
            using var hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, &OnKeyboard, module, 0);

            if (hook.IsInvalid)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            started.SetResult(PInvoke.GetCurrentThreadId());

            // Low-level hook callbacks are delivered while GetMessage pumps sent messages.
            while (PInvoke.GetMessage(out _, default, 0, 0).Value > 0)
            {
            }
        }
        catch (Exception ex)
        {
            started.TrySetException(ex);
            Debug.WriteLine(ex);
        }
        finally
        {
            t_current = null;
            _stopped.SetResult();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT OnKeyboard(int code, WPARAM message, LPARAM data)
    {
        try
        {
            if (code == PInvoke.HC_ACTION && t_current is { _stopping: false } current)
            {
                var key = (VIRTUAL_KEY)Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data.Value).vkCode;

                if (message == PInvoke.WM_KEYUP || message == PInvoke.WM_SYSKEYUP)
                {
                    current._spaceDown &= key != VIRTUAL_KEY.VK_SPACE;
                    current._escapeDown &= key != VIRTUAL_KEY.VK_ESCAPE;
                }
                else if (message == PInvoke.WM_KEYDOWN && current.ShouldHandleKeyDown(key))
                {
                    current._spaceDown |= key == VIRTUAL_KEY.VK_SPACE;
                    current._escapeDown |= key == VIRTUAL_KEY.VK_ESCAPE;

                    var foreground = PInvoke.GetForegroundWindow();

                    if (!HasModifier() && ShouldDispatch(key, foreground))
                    {
                        current._dispatcher.TryEnqueue(() =>
                        {
                            // A key queued before WM_QUIT must not reopen the preview during cleanup.
                            if (!current._stopping)
                            {
                                current._preview.HandleKey(key, foreground);
                            }
                        });
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }

        return PInvoke.CallNextHookEx(default(HHOOK), code, message, data);
    }

    private bool ShouldHandleKeyDown(VIRTUAL_KEY key) => key switch
    {
        VIRTUAL_KEY.VK_SPACE => !_spaceDown,
        VIRTUAL_KEY.VK_ESCAPE => !_escapeDown,
        VIRTUAL_KEY.VK_LEFT or VIRTUAL_KEY.VK_RIGHT or VIRTUAL_KEY.VK_UP or VIRTUAL_KEY.VK_DOWN => _preview.IsWatchingSelection,
        _ => false
    };

    private static bool ShouldDispatch(VIRTUAL_KEY key, HWND foreground)
    {
        if (!ExplorerService.IsExplorer(foreground))
        {
            return key == VIRTUAL_KEY.VK_ESCAPE;
        }

        // Explorer can destroy the rename editor before the UI thread handles Escape.
        return key != VIRTUAL_KEY.VK_ESCAPE || ExplorerService.CanHandleShortcut(foreground);
    }

    private static bool HasModifier() =>
        PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_CONTROL) < 0 ||
        PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_SHIFT) < 0 ||
        PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_MENU) < 0 ||
        PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_LWIN) < 0 ||
        PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_RWIN) < 0;

    public Task StopAsync()
    {
        if (!_stopping)
        {
            _stopping = true;
            if (!_stopped.Task.IsCompleted && !PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, default, default))
            {
                Debug.WriteLine("Could not post WM_QUIT to the keyboard thread.");
            }
        }

        return _stopped.Task;
    }
}
