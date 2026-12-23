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

namespace WinQuickLook.Services;

internal sealed class WindowService
{
    private ReactorWindow? _window;
    private HWND _source;
    private SelectionWatcher? _watcher;

    private PreviewService? _previews;

    public PreviewService Previews => _previews ??= new(
        new DirectoryPreviewHandler(),
        new ImagePreviewHandler(),
        new SvgPreviewHandler(),
        new DocumentPreviewHandler(),
        new PdfPreviewHandler(),
        new MediaPreviewHandler(),
        new TextPreviewHandler(),
        new ShellPreviewHandler(),
        new FilePreviewHandler(),
        new FileSystemHandler());

    public void HandleKey(VIRTUAL_KEY key, HWND foreground)
    {
        if (foreground.IsNull || foreground != PInvoke.GetForegroundWindow())
        {
            return;
        }

        if (key == VIRTUAL_KEY.VK_ESCAPE)
        {
            if (!IsVisible && foreground == _source)
            {
                Hide();
                return;
            }

            // A non-activating preview can gain foreground without a focused XAML control.
            // Leave Escape to WinUI while a menu is open.
            if (_window is { AppWindow.IsVisible: true } window &&
                (foreground == _source || foreground == Win32Interop.GetWindowFromWindowId(window.AppWindow.Id)) &&
                !VisualTreeHelper.GetOpenPopupsForXamlRoot(window.NativeWindow.Content.XamlRoot)
                    .Any(popup => popup.IsLightDismissEnabled))
            {
                if (window.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
                {
                    window.AppWindow.SetPresenter(AppWindowPresenterKind.Default);
                }
                else
                {
                    Hide();
                }
            }

            return;
        }

        if (ExplorerService.GetSelectedPath(foreground) is { } path)
        {
            if (Previews.SelectedPath == path)
            {
                Hide();
                return;
            }

            _watcher?.Dispose();
            _source = foreground;
            _watcher = new SelectionWatcher(foreground, RefreshSelection, UpdateZOrder);

            // Shell preview handlers need a parent HWND even before the first paint.
            _window ??= CreateWindow();
            _ = Previews.ShowAsync(path);
            if (IsVisible)
            {
                UpdateZOrder();
            }
        }
    }

    public bool IsVisible => _window?.AppWindow.IsVisible == true;

    private void UpdateZOrder()
    {
        // The preview must stay above its Explorer window without taking its keyboard focus.
        if (_window?.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            var aboveExplorer = !_source.IsNull && _source == PInvoke.GetForegroundWindow();
            if (presenter.IsAlwaysOnTop != aboveExplorer)
            {
                presenter.IsAlwaysOnTop = aboveExplorer;
            }
        }
    }

    private void RefreshSelection()
    {
        if (!_source.IsNull && ExplorerService.GetSelectedPath(_source) is { } path)
        {
            _ = Previews.FollowSelectionAsync(path);
        }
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

        var foreground = PInvoke.GetForegroundWindow();
        var display = foreground.IsNull
            ? DisplayArea.Primary
            : DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(foreground), DisplayAreaFallback.Primary);

        _window ??= CreateWindow();

        var window = _window.AppWindow;
        var area = display.WorkArea;
        var width = Math.Min(window.Size.Width, area.Width);
        var height = Math.Min(window.Size.Height, area.Height);

        window.MoveAndResize(new RectInt32(
            area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2,
            width, height));

        window.Show(activateWindow: false);
    }

    public void ToggleFullScreen()
    {
        if (_window is { } window)
        {
            window.AppWindow.SetPresenter(window.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen
                ? AppWindowPresenterKind.Default : AppWindowPresenterKind.FullScreen);
        }
    }

    public void Hide() => _ = CloseAsync();

    public ValueTask CloseAsync()
    {
        _watcher?.Dispose();
        _watcher = null;
        _window?.Hide();
        if (_window?.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            _window.AppWindow.SetPresenter(AppWindowPresenterKind.Default);
        }
        _source = default;
        UpdateZOrder();
        return _previews?.CloseAsync() ?? ValueTask.CompletedTask;
    }

    private ReactorWindow CreateWindow()
    {
        var spec = new WindowSpec
        {
            Title = "WinQuickLook",
            Width = 840,
            MinWidth = 420,
            MinHeight = 320,
            Height = 568,
            ActivateOnOpen = false,
            ShowInTaskbar = false,
            ShowInSwitcher = false,
            IsMinimizable = false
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
            if (!IsVisible && Previews.SelectedPath is { } path)
            {
                root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (!IsVisible && Previews.SelectedPath == path)
                    {
                        Show();
                        UpdateZOrder();
                    }
                });
            }
        };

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
