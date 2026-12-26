using System.Collections.Generic;
using System.IO;
using System.Linq;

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
    public static Element Render(PreviewContext context, string? description, BitmapImage? image)
    {
        Element thumbnail = image is null
            ? Icon(FontIcon(context.IsDirectory ? "\uE8B7" : "\uE7C3", fontSize: 64))
            : XamlHost(() => new Image(), control => ((Image)control).Source = image)
                .Width(96).Height(96);

        List<Element> text =
        [
            TextBlock(context.Name).FontSize(20).SemiBold().MaxLines(2).TextWrapping(TextWrapping.Wrap)
                .TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(context.Path)
        ];
        if (description is not null)
        {
            text.Add(TextBlock(description).FontSize(14).Foreground(Theme.Ref("TextFillColorSecondaryBrush"))
                .MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(description));
        }

        text.Add(Details(context).Margin(top: 12));
        // The text gives way in a window that is narrower than the summary.
        return Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
            thumbnail.VerticalAlignment(VerticalAlignment.Top),
            VStack(4, [.. text]).Margin(left: 24).Grid(column: 1))
            .MaxWidth(416).Margin(24).VerticalAlignment(VerticalAlignment.Center);
    }

    private static Element Details(PreviewContext context)
    {
        List<(string Label, string Value)> rows =
        [
            (Strings.Get("ModifiedLabel"), context.Modified.ToString("g")),
            (Strings.Get("CreatedLabel"), context.Created.ToString("g"))
        ];
        // A drive has no parent folder.
        if (Path.GetDirectoryName(context.Path) is { Length: > 0 } folder)
        {
            rows.Add((Strings.Get("LocationLabel"), folder));
        }

        return Grid([GridSize.Auto, GridSize.Star()], [.. rows.Select(_ => GridSize.Auto)],
            [.. rows.SelectMany((row, index) => new Element[]
            {
                TextBlock(row.Label).FontSize(12).Margin(0, 2, 12, 2)
                    .Foreground(Theme.Ref("TextFillColorSecondaryBrush")).Grid(row: index, column: 0),
                TextBlock(row.Value).FontSize(12).Margin(0, 2, 0, 2).MaxLines(2).TextWrapping(TextWrapping.Wrap)
                    .TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(row.Value).Grid(row: index, column: 1)
            })]);
    }
}
