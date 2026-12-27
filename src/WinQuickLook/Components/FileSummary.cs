using System;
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
                .Size(96, 96);

        // The text gives way in a window that is narrower than the summary.
        return Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
            thumbnail.VerticalAlignment(VerticalAlignment.Top),
            VStack(4,
                TextBlock(context.Name).FontSize(20).SemiBold().MaxLines(2).TextWrapping(TextWrapping.Wrap)
                    .TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(context.Path),
                description is null ? null : TextBlock(description).FontSize(14).Foreground(Theme.SecondaryText)
                    .MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(description),
                Details(context).Margin(top: 12)).Margin(left: 24).Grid(column: 1))
            .MaxWidth(416).Margin(24).VerticalAlignment(VerticalAlignment.Center);
    }

    // The title bar shows the name and item count. Lead with the type and leave the space to the list.
    public static Element RenderHeader(PreviewContext context, string? type, BitmapImage? image)
    {
        var modified = $"{Strings.Get("ModifiedLabel")} {context.Modified:g}";
        var details = Path.GetDirectoryName(context.Path) is { Length: > 0 } folder ? $"{modified} · {folder}" : modified;
        Element thumbnail = image is null
            ? Icon(FontIcon(context.IsDirectory ? "\uE8B7" : FileList.Glyph(context.Name), fontSize: 32))
            : XamlHost(() => new Image(), control => ((Image)control).Source = image);

        return Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
            thumbnail.Size(40, 40).VerticalAlignment(VerticalAlignment.Center),
            VStack(0,
                TextBlock(type ?? context.Name).FontSize(14).SemiBold()
                    .MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis),
                TextBlock(details).FontSize(12).Foreground(Theme.SecondaryText)
                    .MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis)
                    .ToolTip($"{details}{Environment.NewLine}{Strings.Get("CreatedLabel")} {context.Created:g}"))
                .VerticalAlignment(VerticalAlignment.Center).Margin(left: 12).Grid(column: 1))
            .Margin(24, 16);
    }

    public static Element RenderWarning(PreviewContext context, string? type, BitmapImage? image, string message) =>
        Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()],
            InfoBar(message, string.Empty).Warning().IsClosable(false).Margin(12),
            Render(context, type, image).Grid(row: 1));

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
                    .Foreground(Theme.SecondaryText).Grid(row: index, column: 0),
                TextBlock(row.Value).FontSize(12).Margin(0, 2, 0, 2).MaxLines(2).TextWrapping(TextWrapping.Wrap)
                    .TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(row.Value).Grid(row: index, column: 1)
            })]);
    }
}
