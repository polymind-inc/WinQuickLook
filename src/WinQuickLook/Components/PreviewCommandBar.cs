using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;

using WinQuickLook.Preview;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal static class PreviewCommandBar
{
    public static Element Render(PreviewSession? session, bool switching)
    {
        var item = session?.Context;
        var details = item switch
        {
            null => "",
            { Size: long size } => FormatSize(size),
            _ => Strings.Format("Created", item.Created)
        };

        if (session?.Detail is { } detail)
        {
            details = $"{detail}   ·   {details}";
        }

        var right = session?.Commands?.Invoke() ?? Caption(item is null ? "" : Strings.Format("Modified", item.Modified));
        var inset = session?.Commands is null ? 12 : 5;

        return FlexRow(
            Caption(switching ? Strings.Get("Loading") : details).Flex(minWidth: 0),
            right.Flex(shrink: 0)
        ) with
        {
            JustifyContent = FlexJustify.SpaceBetween,
            AlignItems = FlexAlign.Center,
            ColumnGap = 8,
            FlexPadding = new Thickness(24, inset, 24, inset)
        };
    }

    private static Element Caption(string text) => TextBlock(text).FontSize(12).MaxLines(1)
        .TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(text)
        .Foreground(Theme.Ref("TextFillColorSecondaryBrush"));

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes == 1 ? Strings.Get("Byte") : Strings.Format("Bytes", bytes);
        }

        string[] units = ["KB", "MB", "GB", "TB", "PB", "EB"];
        var value = (double)bytes;
        var unit = 0;

        while (value >= 1024)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.##} {units[unit - 1]}";
    }
}
