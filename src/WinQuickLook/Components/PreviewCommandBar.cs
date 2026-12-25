using System;
using System.Numerics;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using Windows.UI.ViewManagement;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal static class PreviewCommandBar
{
    public static Element Divider() =>
        Border(TextBlock(string.Empty)).Size(1, 16)
            .Background(Theme.Ref("DividerStrokeColorDefaultBrush"))
            .VerticalAlignment(VerticalAlignment.Center);

    public static Element Render(Element commands) =>
        Border(commands)
            .Background(Theme.Ref("AcrylicInAppFillColorDefaultBrush"))
            .WithBorder(Theme.Ref("SurfaceStrokeColorFlyoutBrush"))
            .CornerRadius(8).Padding(4).Margin(bottom: 16)
            .HorizontalAlignment(HorizontalAlignment.Center)
            .VerticalAlignment(VerticalAlignment.Bottom)
            .OnMountAdd(bar =>
            {
                bar.Shadow = new ThemeShadow();
                bar.Translation = new Vector3(0, 0, 32);
                bar.OpacityTransition = new UISettings().AnimationsEnabled
                    ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(167) }
                    : null;
                bar.Loaded += OnLoaded;
            })
            .OnUnmountAdd(bar =>
            {
                bar.Loaded -= OnLoaded;
                bar.IsHitTestVisible = true;
                bar.OpacityTransition = null;
                bar.Opacity = 1;
                bar.Shadow = null;
                bar.Translation = default;
            });

    private static void OnLoaded(object sender, RoutedEventArgs args)
    {
        var bar = (FrameworkElement)sender;
        if (VisualTreeHelper.GetParent(bar) is not UIElement surface)
        {
            return;
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        var hovering = false;
        var keyboardFocus = false;
        var moved = new PointerEventHandler(OnMoved);
        surface.AddHandler(UIElement.PointerMovedEvent, moved, true);
        bar.PointerEntered += OnEntered;
        bar.PointerExited += OnExited;
        bar.GotFocus += OnGotFocus;
        bar.LostFocus += OnLostFocus;
        bar.Unloaded += OnUnloaded;
        timer.Tick += Hide;
        Reveal();

        void Reveal()
        {
            bar.Opacity = 1;
            bar.IsHitTestVisible = true;
            timer.Stop();
            timer.Start();
        }

        void Hide(object? sender, object args)
        {
            timer.Stop();
            if (hovering || keyboardFocus)
            {
                return;
            }

            bar.Opacity = 0;
            bar.IsHitTestVisible = false;
        }

        void OnMoved(object sender, PointerRoutedEventArgs args) => Reveal();

        void OnEntered(object sender, PointerRoutedEventArgs args) => hovering = true;

        void OnExited(object sender, PointerRoutedEventArgs args)
        {
            hovering = false;
            Reveal();
        }

        void OnGotFocus(object sender, RoutedEventArgs args)
        {
            keyboardFocus = args.OriginalSource is Microsoft.UI.Xaml.Controls.Control { FocusState: FocusState.Keyboard };
            Reveal();
        }

        void OnLostFocus(object sender, RoutedEventArgs args)
        {
            keyboardFocus = false;
            Reveal();
        }

        void OnUnloaded(object sender, RoutedEventArgs args)
        {
            timer.Stop();
            timer.Tick -= Hide;
            surface.RemoveHandler(UIElement.PointerMovedEvent, moved);
            bar.PointerEntered -= OnEntered;
            bar.PointerExited -= OnExited;
            bar.GotFocus -= OnGotFocus;
            bar.LostFocus -= OnLostFocus;
            bar.Unloaded -= OnUnloaded;
        }
    }
}
