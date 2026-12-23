using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

using WinQuickLook.Preview;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal static class FileSummary
{
    public static Element Render(PreviewContext context, string description, BitmapImage? image)
    {
        Element thumbnail = image is null
            ? Icon(FontIcon(context.IsDirectory ? "\uE8B7" : "\uE7C3", fontSize: 80))
            : XamlHost(() => new Image(), control => ((Image)control).Source = image)
                .Width(120).Height(120).Margin(bottom: 8);

        return PreviewHost.Center(
            thumbnail,
            TextBlock(context.Name).FontSize(22).SemiBold().MaxLines(1)
                .TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(context.Path),
            TextBlock(description).Foreground(Theme.Ref("TextFillColorSecondaryBrush"))
                .MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis));
    }
}
