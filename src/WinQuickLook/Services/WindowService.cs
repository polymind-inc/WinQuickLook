using System;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.UI;
using Microsoft.UI.Reactor;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using Windows.Graphics;
using Windows.System;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;

using WinQuickLook.Components;
using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;
using WinQuickLook.Shell;

using WinRT;

namespace WinQuickLook.Services;

internal sealed class WindowService
{
    private ReactorWindow? _window;
    private (RectInt32 Area, uint Dpi)? _lastDisplay;
    private SizeInt32 _normalSize;
    private PreviewSize? _preferredSize;
    private AppWindowPresenter? _previousPresenter;
    private readonly ExplorerSelection _explorer = new(ExplorerService.GetSourceSelection);
    private HWND _pendingSpace;
    private HWND _source;
    private volatile SelectionWatcher? _watcher;

    private PreviewService? _previews;

    public ThemeSetting Theme { get; } = new();

    public WebPreviewHost WebPreviews { get; } = new();

    public PreviewService Previews => _previews ??= new(
        new DirectoryPreviewHandler(),
        new ZipPreviewHandler(),
        new ImagePreviewHandler(),
        new SvgPreviewHandler(),
        new DocumentPreviewHandler(WebPreviews),
        new FontPreviewHandler(WebPreviews),
        new PdfPreviewHandler(),
        new MediaPreviewHandler(),
        new TextPreviewHandler(),
        new ImagePreviewHandler(probe: true),
        new ShellPreviewHandler(),
        new TextPreviewHandler(fallback: true),
        new FilePreviewHandler(),
        new FileSystemHandler());

    // The keyboard hook checks this on its own thread before querying the foreground window.
    public bool IsWatchingSelection => _watcher is not null;

    public void HandleKey(VIRTUAL_KEY key, HWND foreground)
    {
        if (foreground.IsNull || foreground != PInvoke.GetForegroundWindow())
        {
            return;
        }

        if (key == VIRTUAL_KEY.VK_ESCAPE)
        {
            var fromExplorer = foreground == _source || foreground == _pendingSpace;
            if (!IsVisible && fromExplorer)
            {
                Hide();
                return;
            }

            // A non-activating preview can gain foreground without a focused XAML control.
            // Leave Escape to WinUI while a menu is open.
            if (_window is { AppWindow.IsVisible: true } window &&
                (fromExplorer || foreground == Win32Interop.GetWindowFromWindowId(window.AppWindow.Id)) &&
                !VisualTreeHelper.GetOpenPopupsForXamlRoot(window.NativeWindow.Content.XamlRoot)
                    .Any(popup => popup.IsLightDismissEnabled))
            {
                if (window.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
                {
                    RestorePresenter();
                }
                else
                {
                    Hide();
                }
            }

            return;
        }

        if (key != VIRTUAL_KEY.VK_SPACE)
        {
            // Explorer may omit both focus and selection events for arrow keys.
            // The hook runs before Explorer moves the selection.
            _watcher?.ScheduleRefresh(foreground);
            return;
        }

        if (!ExplorerService.CanHandleShortcut(foreground))
        {
            return;
        }

        if (_pendingSpace == foreground)
        {
            Hide();
            return;
        }

        // Start watching before the first read so a change during a slow
        // Explorer call can replace the pending selection.
        if (!IsVisible && _previews?.SelectedPath is null)
        {
            Watch(foreground);
        }

        _pendingSpace = foreground;
        _explorer.Query(foreground, CompleteSpace);
    }

    private void Watch(HWND source)
    {
        _watcher?.Dispose();
        _source = source;
        _watcher = new SelectionWatcher(source, RefreshSelection, UpdateZOrder);
    }

    private void CompleteSpace(ExplorerService.Selection? selection)
    {
        var foreground = _pendingSpace;
        _pendingSpace = default;
        if (selection is not { Path: { } path } || !ExplorerService.CanHandleShortcut(foreground))
        {
            if (!IsVisible && _previews?.SelectedPath is null)
            {
                Hide();
            }

            return;
        }

        if (Previews.SelectedPath == path)
        {
            Hide();
            return;
        }

        if (_source != foreground)
        {
            Watch(foreground);
        }

        // Shell preview handlers need a parent HWND even before the first paint.
        _window ??= CreateWindow();
        _ = Previews.ShowAsync(path);
        if (IsVisible)
        {
            UpdateZOrder();
        }
    }

    public nint Handle => Win32Interop.GetWindowFromWindowId(_window!.AppWindow.Id);

    public bool IsVisible => _window?.AppWindow.IsVisible == true;

    // Native AOT trims the OverlappedPresenter projection unless the cast is declared.
    // Without it the type test is always false.
    [DynamicWindowsRuntimeCast(typeof(OverlappedPresenter))]
    private void UpdateZOrder()
    {
        // The preview must stay above its Explorer window without taking its keyboard focus.
        if (_window?.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            var foreground = PInvoke.GetForegroundWindow();
            var aboveExplorer = !_source.IsNull && _source == foreground;
            if (presenter.IsAlwaysOnTop != aboveExplorer)
            {
                presenter.IsAlwaysOnTop = aboveExplorer;
                if (!aboveExplorer && IsVisible && !foreground.IsNull && foreground != Handle)
                {
                    // Demotion alone leaves us first among ordinary windows. Never
                    // use a potentially topmost foreground HWND as the insert target.
                    _window.AppWindow.MoveInZOrderAtBottom();
                }
            }
        }
    }

    private void RefreshSelection()
    {
        var source = _source;
        if (source.IsNull || !ExplorerService.CanHandleShortcut(source))
        {
            return;
        }

        if (!_pendingSpace.IsNull)
        {
            if (source == _pendingSpace)
            {
                _explorer.Query(source, CompleteSpace);
            }

            return;
        }

        _explorer.Query(source, result =>
        {
            if (result is not { } selection || !ExplorerService.CanHandleShortcut(source))
            {
                return;
            }

            _ = Previews.FollowSelectionAsync(selection.Path);
            // A visible window can be waiting for another selection after
            // losing its visual. Keep watching until the user closes it.
            if (selection.Path is null && !IsVisible)
            {
                Hide();
            }
        });
    }

    public void Toggle()
    {
        if (IsVisible || !_source.IsNull)
        {
            Hide();
        }
        else
        {
            Show();
        }
    }

    public void Show()
    {
        if (IsVisible)
        {
            return;
        }

        var foreground = _source.IsNull ? PInvoke.GetForegroundWindow() : _source;
        var display = foreground.IsNull
            ? DisplayArea.Primary
            : DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(foreground), DisplayAreaFallback.Primary);

        _window ??= CreateWindow();

        var window = _window.AppWindow;
        var area = display.WorkArea;
        // Move the hidden window first so PerMonitorV2 applies the destination DPI
        // before we calculate the final bounds in physical pixels.
        var moved = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Primary).DisplayId != display.DisplayId;
        if (moved)
        {
            window.MoveAndResize(PreviewBounds.Center(area, window.Size));
        }

        SizePreview(window, area, opening: true);
        window.Show(activateWindow: false);
    }

    [DynamicWindowsRuntimeCast(typeof(OverlappedPresenter))]
    private void SizePreview(AppWindow window, RectInt32 area, bool opening)
    {
        if (window.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored })
        {
            return;
        }

        var preferred = Previews.Session?.PreferredSize;
        var dpi = PInvoke.GetDpiForWindow(new HWND(Win32Interop.GetWindowFromWindowId(window.Id)));
        if (_lastDisplay is not { } last || !last.Area.Equals(area) || last.Dpi != dpi)
        {
            _normalSize = PreviewBounds.InitialSize(area, dpi);
            _lastDisplay = (area, dpi);
        }
        else if (!opening && preferred == _preferredSize)
        {
            return;
        }
        else
        {
            _normalSize = PreviewBounds.RememberNormalSize(_normalSize, dpi, _preferredSize, window.Size);
        }

        var size = PreviewBounds.Fit(_normalSize, dpi, preferred);
        _preferredSize = preferred;
        var bounds = PreviewBounds.Center(area, size);
        if (!opening)
        {
            if (window.Size.Equals(size))
            {
                return;
            }

            bounds.X = Math.Clamp(window.Position.X + (window.Size.Width - bounds.Width) / 2, area.X, area.X + area.Width - bounds.Width);
            bounds.Y = Math.Clamp(window.Position.Y + (window.Size.Height - bounds.Height) / 2, area.Y, area.Y + area.Height - bounds.Height);
        }

        window.MoveAndResize(bounds);
    }

    private void ResizeVisiblePreview()
    {
        if (_window is { AppWindow.IsVisible: true } window && !Previews.IsLoading)
        {
            var display = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary);
            SizePreview(window.AppWindow, display.WorkArea, opening: false);
        }
    }

    public void ToggleFullScreen()
    {
        if (_window is not { } window)
        {
            return;
        }

        if (_previousPresenter is not null)
        {
            RestorePresenter();
            return;
        }

        var presenter = window.AppWindow.Presenter;
        window.AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        _previousPresenter = presenter;
    }

    private void RestorePresenter()
    {
        if (_previousPresenter is { } presenter && _window is { } window)
        {
            window.AppWindow.SetPresenter(presenter);
            _previousPresenter = null;
            ResizeVisiblePreview();
            UpdateZOrder();
        }
    }

    public void Hide() => _ = CloseAsync();

    public async ValueTask ShutdownAsync()
    {
        var closing = CloseAsync();
        var explorer = _explorer.DisposeAsync();
        var cleanup = WebPreviews.ShutdownAsync();
        await closing;
        await cleanup;
        await explorer;
    }

    public ValueTask CloseAsync()
    {
        _pendingSpace = default;
        _explorer.Cancel();
        _watcher?.Dispose();
        _watcher = null;
        _window?.Hide();
        RestorePresenter();
        _source = default;
        UpdateZOrder();
        return _previews?.CloseAsync() ?? ValueTask.CompletedTask;
    }

    private ReactorWindow CreateWindow()
    {
        var spec = new WindowSpec
        {
            Title = "WinQuickLook",
            MinWidth = PreviewBounds.MinWidth,
            MinHeight = PreviewBounds.MinHeight,
            ActivateOnOpen = false,
            ShowInTaskbar = false,
            ShowInSwitcher = false,
            IsMinimizable = false,
            IsMaximizable = false
        };

        var window = ReactorApp.OpenWindow(spec, () => new PreviewWindow(this));

        var root = window.NativeWindow.Content;
        PreviewShortcuts.Add(root, VirtualKey.F11, ToggleFullScreen);

        window.NativeWindow.Activated += (_, args) =>
        {
            // Explorer retains focus until the user explicitly activates the preview.
            if (args.WindowActivationState != WindowActivationState.Deactivated && root.XamlRoot is { } xamlRoot &&
                FocusManager.GetFocusedElement(xamlRoot) is null &&
                FocusManager.FindFirstFocusableElement(root) is UIElement first)
            {
                first.Focus(FocusState.Programmatic);
            }
        };

        // Wait for the first renderable state (content, error, or slow-load indicator).
        // Let Reactor process the notification before revealing the reused window.
        Previews.PropertyChanged += (_, _) =>
        {
            if (IsVisible)
            {
                ResizeVisiblePreview();
            }

            if (Previews.SelectedPath is not null)
            {
                var source = _source;
                var display = Previews.CreateDisplayCallback(EnsureVisible, play => _explorer.CheckPlayback(source, play));
                root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => display());
            }
        };

        bool EnsureVisible()
        {
            if (!IsVisible)
            {
                Show();
                UpdateZOrder();
            }

            return IsVisible;
        }

        window.Closing += (_, args) =>
        {
            if (args.Reason == WindowCloseReason.UserClosed)
            {
                args.Cancel = true;
                Hide();
            }
        };

        return window;
    }
}
