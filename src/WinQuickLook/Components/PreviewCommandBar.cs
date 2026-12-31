using System;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal static class PreviewCommandBar
{
    // Share immutable descriptions. Controls, transitions and callbacks belong to each mount.
    private static readonly BorderElement s_frame = Border(null)
        .Background(Theme.Ref("AcrylicInAppFillColorDefaultBrush"))
        .WithBorder(Theme.Ref("SurfaceStrokeColorFlyoutBrush"))
        .CornerRadius(8).Padding(4).Margin(bottom: 16)
        .HorizontalAlignment(HorizontalAlignment.Center)
        .VerticalAlignment(VerticalAlignment.Bottom)
        .OnMountAdd(element => element.Shadow = new ThemeShadow())
        .OnUnmountAdd(element => element.Shadow = null)
        .Translation(0, 0, 32);

    private static readonly ButtonElement s_button = Button(string.Empty).SubtleButton().Padding(0).Size(34, 32);

    public static Element Divider { get; } = Border(null).Size(1, 16).Background(Theme.DividerStroke)
        .VerticalAlignment(VerticalAlignment.Center);

    public static ButtonElement IconButton(string glyph, string key, Action click)
    {
        var button = s_button with { ContentElement = Icon(FontIcon(glyph, fontSize: 14)), OnClick = click };
        return button.AutomationName(Strings.Get(key)).ToolTip(PreviewShortcuts.ToolTip(key));
    }

    public static Element Overlay(Element content, Func<RenderContext, Element> commands) =>
        Memo(context =>
        {
            var surface = context.UseElementRef<Grid>();
            var (visible, setVisible) = context.UseState(true);
            var hovering = context.UseRef(false);
            var keyboardFocus = context.UseRef(false);
            var timer = context.UseMemo(() => new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) });

            void Reveal()
            {
                setVisible(true);
                timer.Stop();
                timer.Start();
            }

            context.UseEffect(() =>
            {
                var grid = surface.Current!;
                var moved = new PointerEventHandler((_, _) => Reveal());
                void Hide(object? sender, object args)
                {
                    timer.Stop();
                    if (!hovering.Current && !keyboardFocus.Current)
                    {
                        setVisible(false);
                    }
                }

                // ScrollViewer handles pointer moves before they reach the overlay.
                grid.AddHandler(UIElement.PointerMovedEvent, moved, true);
                timer.Tick += Hide;
                timer.Start();
                return () =>
                {
                    timer.Stop();
                    timer.Tick -= Hide;
                    grid.RemoveHandler(UIElement.PointerMovedEvent, moved);
                };
            });

            var bar = (s_frame with { Child = Memo(commands) })
                .OpacityTransition(TimeSpan.FromMilliseconds(167))
                .Opacity(visible ? 1 : 0)
                .IsHitTestVisible(visible)
                .OnPointerEntered((_, _) => hovering.Current = true)
                .OnPointerExited((_, _) =>
                {
                    hovering.Current = false;
                    Reveal();
                })
                .OnGotFocus((_, args) =>
                {
                    keyboardFocus.Current = args.OriginalSource is Control { FocusState: FocusState.Keyboard };
                    Reveal();
                })
                .OnLostFocus((_, _) =>
                {
                    keyboardFocus.Current = false;
                    Reveal();
                });

            return Grid([GridSize.Star()], [GridSize.Star()], content, bar).Ref(surface);
        }, commands);
}
