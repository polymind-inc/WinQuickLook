using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using WinQuickLook.Preview;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal static class PreviewHost
{
    public static Element Render(string? path, PreviewSession? session, string? error)
    {
        Element content = (path, session, error) switch
        {
            (_, _, not null) => InfoBar(Strings.Get("Error"), error).Error().IsClosable(false).Margin(24),
            (null, _, _) => Center(
                Icon(FontIcon("\uE8B7", fontSize: 56)),
                TextBlock(Strings.Get("Select")).FontSize(20).SemiBold(),
                TextBlock(Strings.Get("Hint"))),
            (_, null, _) => Center(ProgressRing().AutomationName(Strings.Get("Loading")).Size(32, 32).IsActive()),
            _ => session.Render().WithKey(session.VisualKey)
        };

        if (error is null && session?.Commands is { } commands)
        {
            content = PreviewCommandBar.Overlay(content, commands).WithKey(session.RenderKey + "-bar");
        }

        return Border(content).Background(Theme.LayerFill);
    }

    private static readonly ScrollViewerElement s_zoomViewer = ScrollViewer(Empty())
        .HorizontalScrollMode(ScrollMode.Enabled)
        .ZoomMode(ZoomMode.Enabled)
        .HorizontalContentAlignment(HorizontalAlignment.Center)
        .VerticalContentAlignment(VerticalAlignment.Center)
        .OnUnmountAdd(element => element.KeyboardAccelerators.Clear());

    internal static ScrollViewerElement ZoomViewer(Element content) => s_zoomViewer with { Child = content };

    internal static Element Center(params Element[] children) =>
        FlexColumn(children) with
        {
            JustifyContent = FlexJustify.Center,
            AlignItems = FlexAlign.Center,
            RowGap = 10,
            FlexPadding = new Thickness(24)
        };
}
