using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.SystemServices;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

using IServiceProvider = Windows.Win32.System.Com.IServiceProvider;

namespace WinQuickLook.Shell;

internal static class ExplorerService
{
    public static bool IsExplorer(HWND window) =>
        GetClassName(window) is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW";

    private static string GetClassName(HWND window)
    {
        Span<char> buffer = stackalloc char[128];
        return new string(buffer[..PInvoke.GetClassName(window, buffer)]);
    }

    // A null result means Explorer could not be queried. A null Path is a
    // successful query without a single previewable filesystem item.
    internal readonly record struct Selection(string? Path);

    public static Selection? GetSelection(HWND foreground)
    {
        var info = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };

        if (foreground != PInvoke.GetForegroundWindow() || !PInvoke.GetGUIThreadInfo(0, ref info) ||
            info.flags != 0 || !info.hwndCaret.IsNull || info.hwndFocus.IsNull ||
            GetClassName(info.hwndFocus) is "Edit" or "Microsoft.UI.Content.DesktopChildSiteBridge")
        {
            return null;
        }

        return GetSourceSelection(foreground);
    }

    // Playback can finish loading after the preview takes focus. Read the original
    // Explorer window's active view without using keyboard eligibility as a filter.
    public static Selection? GetSourceSelection(HWND source)
    {
        if (source.IsNull)
        {
            return null;
        }

        try
        {
            var windows = ShellWindows.CreateInstance<IShellWindows>();

            if (GetClassName(source) is "Progman" or "WorkerW")
            {
                var empty = default(ComVariant);
                var hr = windows.FindWindowSW(empty, empty, ShellWindowTypeConstants.SWC_DESKTOP, out _,
                    ShellWindowFindWindowOptions.SWFO_NEEDDISPATCH, out var desktop);

                return hr.Value == 0 ? GetPath(desktop) : null;
            }

            if (windows.get_Count(out var count).Failed)
            {
                return null;
            }

            for (var i = 0; i < count; i++)
            {
                var hr = windows.Item(ComVariant.Create(i), out var item);

                if (hr.Value == 0 && item is IWebBrowserApp browser &&
                    browser.get_HWND(out var handle).Succeeded && new HWND(handle.Value) == source &&
                    GetPath(item) is { } path)
                {
                    return path;
                }
            }
        }
        catch (COMException)
        {
            // Explorer can close or navigate away during a selection query.
        }

        return null;
    }

    private static unsafe Selection? GetPath(IDispatch window)
    {
        if (window is not IServiceProvider provider ||
            provider.QueryService<IShellBrowser>(PInvoke.SID_STopLevelBrowser, out var browser).Failed)
        {
            return null;
        }

        if (browser.QueryActiveShellView(out var view).Failed)
        {
            return null;
        }

        // Multiple Explorer tabs can share a top-level HWND.
        if (view is not IFolderView2 folder || view.GetWindow(out var hwnd).Failed ||
            !PInvoke.IsWindowVisible(hwnd) || folder.GetSelection(false, out var selection).Failed)
        {
            return null;
        }

        if (selection is null)
        {
            return new Selection(null);
        }

        if (selection.GetCount(out var count).Failed)
        {
            return null;
        }

        if (count != 1)
        {
            return new Selection(null);
        }

        if (selection.GetItemAt(0, out var file).Failed)
        {
            return null;
        }

        if (file.GetDisplayName(SIGDN.SIGDN_FILESYSPATH, out var name).Failed)
        {
            return file.GetAttributes(SFGAO_FLAGS.SFGAO_FILESYSTEM, out var attributes).Succeeded &&
                !attributes.HasFlag(SFGAO_FLAGS.SFGAO_FILESYSTEM) ? new Selection(null) : null;
        }

        try
        {
            return new Selection(name.ToString());
        }
        finally
        {
            Marshal.FreeCoTaskMem((nint)name.Value);
        }
    }
}
