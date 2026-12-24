using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

using Microsoft.UI;
using Microsoft.UI.Reactor;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using Windows.Graphics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

using WinQuickLook.Services;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook;

internal sealed class App : IDisposable
{
    private KeyboardHookService? _keyboard;

    public void Start()
    {
        ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;

        var preview = new WindowService();
        _keyboard = new KeyboardHookService(preview);
        var icon = WindowIcon.FromPath(Path.Combine(AppContext.BaseDirectory, "Icon.ico"));
        var tray = ReactorApp.OpenTrayIcon(new TrayIconSpec(icon, "WinQuickLook"));

        tray.Click += (_, _) => preview.Toggle();
        tray.RightClick += (_, _) => tray.ShowFlyout(XamlHost(() => CreateMenu(tray, preview)));
    }

    private MenuFlyoutPresenter CreateMenu(ReactorTrayIcon tray, WindowService preview)
    {
        var toggle = new MenuFlyoutItem
        {
            Text = Strings.Get(preview.IsVisible ? "Hide" : "Show"),
            Icon = new FontIcon { Glyph = preview.IsVisible ? "\uED1A" : "\uE890" }
        };
        var startup = new ToggleMenuFlyoutItem
        {
            Text = Strings.Get("Startup"),
            IsEnabled = false
        };
        var exit = new MenuFlyoutItem
        {
            Text = Strings.Get("Exit"),
            Icon = new FontIcon { Glyph = "\uE8BB" }
        };

        toggle.Click += (_, _) =>
        {
            tray.HideFlyout();
            preview.Toggle();
        };
        async Task UpdateStartupAsync(bool? enable = null)
        {
            startup.IsEnabled = false;
            var state = await StartupService.GetStateAsync(enable);
            (startup.IsChecked, startup.IsEnabled) = StartupService.MenuState(state);
        }

        startup.Click += async (_, _) =>
        {
            var requested = startup.IsChecked;
            // ToggleMenuFlyoutItem toggles optimistically. Wait for Windows to confirm.
            startup.IsChecked = !requested;
            await UpdateStartupAsync(requested);
        };
        exit.Click += async (_, _) =>
        {
            tray.HideFlyout();
            Dispose();
            await ExitAsync(preview.CloseAsync, () => ReactorApp.Exit(), TimeSpan.FromSeconds(2));
        };

        var menu = new MenuFlyoutPresenter
        {
            MinWidth = 180,
            MinHeight = 0,
            Padding = new Thickness(4),
            ItemsSource = new MenuFlyoutItemBase[] { toggle, startup, new MenuFlyoutSeparator(), exit }
        };
        menu.Loaded += async (_, _) =>
        {
            FitTrayWindow(menu);
            toggle.Focus(FocusState.Programmatic);
            await UpdateStartupAsync();
        };
        return menu;
    }

    internal static async Task ExitAsync(Func<ValueTask> close, Action exit, TimeSpan timeout)
    {
        try
        {
            // A third-party Shell handler may never return from Unload.
            await close().AsTask().WaitAsync(timeout);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        finally
        {
            exit();
        }
    }

    private static void FitTrayWindow(MenuFlyoutPresenter menu)
    {
        // Reactor's tray host starts at a fixed size. Fit it to the native menu
        // and keep the popup above the taskbar, including on high-DPI displays.
        var root = menu.XamlRoot;
        var window = AppWindow.GetFromWindowId(root.ContentIslandEnvironment.AppWindowId);
        menu.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var frame = window.Size;
        var client = window.ClientSize;
        var width = (int)Math.Ceiling(menu.DesiredSize.Width * root.RasterizationScale) + frame.Width - client.Width;
        var height = (int)Math.Ceiling(menu.DesiredSize.Height * root.RasterizationScale) + frame.Height - client.Height;
        var origin = window.Position;
        if (PInvoke.GetCursorPos(out var point))
        {
            var area = DisplayArea.GetFromPoint(new PointInt32(point.X, point.Y), DisplayAreaFallback.Nearest).WorkArea;
            origin.X = Math.Clamp(point.X - width / 2, area.X, area.X + Math.Max(0, area.Width - width));
            origin.Y = Math.Clamp(point.Y - height < area.Y ? point.Y : point.Y - height,
                area.Y, area.Y + Math.Max(0, area.Height - height));
        }

        // Bypass the default minimum tracking height of an overlapped window.
        var handle = new HWND(Win32Interop.GetWindowFromWindowId(window.Id));
        PInvoke.SetWindowPos(handle, default, origin.X, origin.Y, width, height,
            SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
    }

    public void Dispose()
    {
        _keyboard?.Dispose();
        _keyboard = null;
    }
}
