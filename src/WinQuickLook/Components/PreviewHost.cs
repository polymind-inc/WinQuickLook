using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;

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
            (_, null, _) => Center(ProgressRing().AutomationName(Strings.Get("Loading")).Width(32).Height(32).IsActive()),
            _ => session.Render().WithKey(session.RenderKey)
        };

        if (error is null && session?.Commands is { } commands)
        {
            content = Grid([GridSize.Star()], [GridSize.Star()], content, PreviewCommandBar.Render(commands()).WithKey(session.RenderKey + "-bar"));
        }

        return Border(content).Background(Theme.Ref("LayerFillColorDefaultBrush"));
    }

    internal static Element Center(params Element[] children) =>
        FlexColumn(children) with
        {
            JustifyContent = FlexJustify.Center,
            AlignItems = FlexAlign.Center,
            RowGap = 10,
            FlexPadding = new Thickness(24)
        };
}
