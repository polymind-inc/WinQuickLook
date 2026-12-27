using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.SystemServices;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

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

    public static bool CanHandleShortcut(HWND foreground)
    {
        var info = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };

        return foreground == PInvoke.GetForegroundWindow() && PInvoke.GetGUIThreadInfo(0, ref info) &&
            info.flags == 0 && info.hwndCaret.IsNull && !info.hwndFocus.IsNull &&
            GetClassName(info.hwndFocus) is not ("Edit" or "Microsoft.UI.Content.DesktopChildSiteBridge");
    }

    // A null result means Explorer could not be queried. A null Path is a
    // successful query without a single previewable filesystem item.
    internal readonly record struct Selection(string? Path);

    public static Selection? GetSelection(HWND foreground) =>
        CanHandleShortcut(foreground) ? GetSourceSelection(foreground) : null;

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
            ShellInterfaces.CoCreateInstance(typeof(ShellWindows).GUID, 0, CLSCTX.CLSCTX_SERVER,
                typeof(IShellWindows).GUID, out IShellWindows windows).ThrowOnFailure();
            using var windowsScope = new UniqueComScope(windows);

            if (GetClassName(source) is "Progman" or "WorkerW")
            {
                var empty = default(ComVariant);
                var hr = windows.FindWindowSW(empty, empty, ShellWindowTypeConstants.SWC_DESKTOP, out _,
                    ShellWindowFindWindowOptions.SWFO_NEEDDISPATCH, out var desktop);
                using var desktopScope = new UniqueComScope(desktop);

                return hr.Value == 0 ? GetPath(desktop) : null;
            }

            if (windows.get_Count(out var count).Failed)
            {
                return null;
            }

            for (var i = 0; i < count; i++)
            {
                var hr = windows.Item(ComVariant.Create(i), out var item);
                using var itemScope = new UniqueComScope(item);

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
        if (window is not IShellServiceProvider provider ||
            provider.QueryService(PInvoke.SID_STopLevelBrowser, typeof(IShellBrowser).GUID, out var browser).Failed)
        {
            return null;
        }

        using var browserScope = new UniqueComScope(browser);
        if (browser.QueryActiveShellView(out var view).Failed)
        {
            return null;
        }

        using var viewScope = new UniqueComScope(view);
        // Multiple Explorer tabs can share a top-level HWND.
        if (view is not IFolderView2 folder || view.GetWindow(out var hwnd).Failed || !PInvoke.IsWindowVisible(hwnd))
        {
            return null;
        }

        if (folder.GetSelection(false, out var selection).Failed)
        {
            // The shell can fail to return an array for an empty selection.
            // Preserve the pending request unless the view confirms deselection.
            return folder.ItemCount(_SVGIO.SVGIO_SELECTION, out var selected).Succeeded && selected == 0
                ? new Selection(null)
                : null;
        }

        using var selectionScope = new UniqueComScope(selection);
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

        using var fileScope = new UniqueComScope(file);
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
