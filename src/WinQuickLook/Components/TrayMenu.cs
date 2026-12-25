using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

using Windows.Foundation;
using Windows.Graphics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

using WinQuickLook.Services;

using WinRT;

namespace WinQuickLook.Components;

// WinUI opens a MenuFlyout only from an element in a window. An invisible window at the pointer
// provides that element, and WinUI draws, places and dismisses the menu.
internal sealed class TrayMenu
{
    private readonly Window _window;
    private readonly Grid _anchor = new();
    private readonly MenuFlyout _menu;
    private readonly FontIcon _toggleIcon = new();
    private readonly MenuFlyoutItem _toggle = new();
    private readonly ToggleMenuFlyoutItem _startup = new() { Text = Strings.Get("Startup"), IsEnabled = false };
    private readonly List<(ElementTheme Value, RadioMenuFlyoutItem Item)> _themes = [];
    private readonly ThemeSetting _theme;
    private Action? _pending;
    private bool _isOpen;
    private bool _exiting;

    public TrayMenu(ThemeSetting theme, Action toggle, Func<Task> exit)
    {
        _theme = theme;
        var settings = new MenuFlyoutSubItem
        {
            Text = Strings.Get("Settings"),
            Icon = new FontIcon { Glyph = "\uE713" },
            Items = { _startup, new MenuFlyoutSeparator() }
        };
        foreach (var value in new[] { ElementTheme.Default, ElementTheme.Light, ElementTheme.Dark })
        {
            var item = new RadioMenuFlyoutItem { Text = Strings.Get(value.ToString()) };
            item.Click += (_, _) => theme.Set(value);
            _themes.Add((value, item));
            settings.Items.Add(item);
        }

        var close = new MenuFlyoutItem { Text = Strings.Get("Exit") };
        _menu = new MenuFlyout
        {
            ShouldConstrainToRootBounds = false,
            Items = { _toggle, settings, new MenuFlyoutSeparator(), close }
        };
        // Explorer receives the click on the tray icon, so WinUI sees no mouse input and would
        // use the taller touch layout. Windows shows its own tray menus with the mouse layout.
        var padding = (Thickness)Application.Current.Resources["MenuFlyoutItemThemePaddingNarrow"];
        foreach (var item in _menu.Items.Concat(settings.Items).Where(item => item is not MenuFlyoutSeparator))
        {
            item.Padding = padding;
        }

        _toggle.Icon = _toggleIcon;
        _window = CreateWindow(_anchor);

        _toggle.Click += (_, _) => RunAfterClose(toggle);
        _startup.Click += async (_, _) =>
        {
            var requested = _startup.IsChecked;
            // ToggleMenuFlyoutItem toggles optimistically. Wait for Windows to confirm.
            _startup.IsChecked = !requested;
            await UpdateStartupAsync(requested);
        };
        close.Click += (_, _) =>
        {
            _exiting = true;
            RunAfterClose(async () => await exit());
        };
        _menu.Opened += (_, _) => _isOpen = true;
        _menu.Closed += (_, _) =>
        {
            _isOpen = false;
            _window.AppWindow.Hide();
            RunPending();
        };
        _window.AppWindow.Closing += (_, args) =>
        {
            // Alt+F4 closes the menu. The window is reused the next time.
            args.Cancel = true;
            _menu.Hide();
        };
        _window.Activated += (_, args) =>
        {
            // UI Automation briefly deactivates the window when it expands a submenu.
            if (args.WindowActivationState == WindowActivationState.Deactivated &&
                PInvoke.GetForegroundWindow() != Handle(_window))
            {
                _menu.Hide();
            }
        };
    }

    // Click can arrive before or after Closed. WinUI crashes if the application exits
    // while it is still closing the menu, so wait for both.
    private void RunAfterClose(Action action)
    {
        _pending = action;
        if (!_isOpen)
        {
            RunPending();
        }
    }

    private void RunPending()
    {
        if (_pending is { } action)
        {
            _pending = null;
            _window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => action());
        }
    }

    public async Task ShowAsync(bool previewVisible)
    {
        // Closing a preview can take a moment. A menu opened meanwhile would still be open at exit.
        if (_exiting || !PInvoke.GetCursorPos(out var point))
        {
            return;
        }

        _toggle.Text = Strings.Get(previewVisible ? "Hide" : "Show");
        _toggleIcon.Glyph = previewVisible ? "\uED1A" : "\uE890";
        foreach (var (value, item) in _themes)
        {
            item.IsChecked = value == _theme.Value;
        }

        _window.AppWindow.MoveAndResize(new RectInt32(point.X, point.Y, 1, 1));
        _window.Activate();
        // The menu closes on deactivation, so its window must own the foreground.
        PInvoke.SetForegroundWindow(Handle(_window));
        if (_anchor.IsLoaded)
        {
            Open();
        }
        else
        {
            _anchor.Loaded += OnLoaded;
        }

        await UpdateStartupAsync();
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        _anchor.Loaded -= OnLoaded;
        Open();
    }

    private void Open() => _menu.ShowAt(_anchor, new FlyoutShowOptions
    {
        Position = new Point(0, 0),
        Placement = FlyoutPlacementMode.TopEdgeAlignedLeft
    });

    private async Task UpdateStartupAsync(bool? enable = null)
    {
        _startup.IsEnabled = false;
        var state = await StartupService.GetStateAsync(enable);
        (_startup.IsChecked, _startup.IsEnabled) = StartupService.MenuState(state);
    }

    [DynamicWindowsRuntimeCast(typeof(OverlappedPresenter))]
    private static Window CreateWindow(UIElement content)
    {
        var window = new Window { Content = content, Title = "WinQuickLook" };
        window.AppWindow.IsShownInSwitchers = false;
        if (window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }

        var handle = Handle(window);
        var style = PInvoke.GetWindowLong(handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        _ = PInvoke.SetWindowLong(handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, style | (int)WINDOW_EX_STYLE.WS_EX_LAYERED);
        PInvoke.SetLayeredWindowAttributes(handle, default, 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        return window;
    }

    private static HWND Handle(Window window) => new(Win32Interop.GetWindowFromWindowId(window.AppWindow.Id));
}
