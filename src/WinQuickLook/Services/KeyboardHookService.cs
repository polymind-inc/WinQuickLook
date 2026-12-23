using System;
using System.ComponentModel;
using System.Diagnostics;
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

internal sealed class KeyboardHookService : IDisposable
{
    private readonly TaskCompletionSource<uint> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _thread;
    private readonly DispatcherQueue _dispatcher;
    private readonly WindowService _preview;
    private bool _spaceDown;

    public KeyboardHookService(WindowService preview)
    {
        _preview = preview;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _thread = new Thread(Run) { IsBackground = true, Name = "WinQuickLook keyboard" };
        _thread.Start();
        _started.Task.GetAwaiter().GetResult();
    }

    private void Run()
    {
        HOOKPROC callback = OnKeyboard;

        try
        {
            PInvoke.PeekMessage(out _, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);

            using var module = PInvoke.GetModuleHandle((string)null!);
            using var hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, callback, module, 0);

            if (hook.IsInvalid)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            _started.SetResult(PInvoke.GetCurrentThreadId());

            // Low-level hook callbacks are delivered while GetMessage pumps sent messages.
            while (PInvoke.GetMessage(out _, default, 0, 0).Value > 0)
            {
            }
        }
        catch (Exception ex)
        {
            _started.TrySetException(ex);
            Debug.WriteLine(ex);
        }
        finally
        {
            GC.KeepAlive(callback);
        }
    }

    private LRESULT OnKeyboard(int code, WPARAM message, LPARAM data)
    {
        try
        {
            if (code == PInvoke.HC_ACTION)
            {
                var key = (VIRTUAL_KEY)Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data.Value).vkCode;

                if (key == VIRTUAL_KEY.VK_SPACE && (message == PInvoke.WM_KEYUP || message == PInvoke.WM_SYSKEYUP))
                {
                    _spaceDown = false;
                }
                else if (message == PInvoke.WM_KEYDOWN &&
                         (key == VIRTUAL_KEY.VK_ESCAPE || (key == VIRTUAL_KEY.VK_SPACE && !_spaceDown)))
                {
                    _spaceDown |= key == VIRTUAL_KEY.VK_SPACE;

                    var foreground = PInvoke.GetForegroundWindow();

                    if (!HasModifier() && (key == VIRTUAL_KEY.VK_ESCAPE || ExplorerService.IsExplorer(foreground)))
                    {
                        _dispatcher.TryEnqueue(() => _preview.HandleKey(key, foreground));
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

    private static bool HasModifier() =>
        PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_CONTROL) < 0 ||
        PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_SHIFT) < 0 ||
        PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_MENU) < 0 ||
        PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_LWIN) < 0 ||
        PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_RWIN) < 0;

    public void Dispose()
    {
        if (_thread.IsAlive && PInvoke.PostThreadMessage(_started.Task.Result, PInvoke.WM_QUIT, default, default))
        {
            _thread.Join();
        }
    }
}
