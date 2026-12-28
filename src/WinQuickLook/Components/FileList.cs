using System;
using System.Linq;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal static class FileList
{
    private const int RowHeight = 32;
    private const int Indent = 20;
    // Leave room for the name when an archive is deeply nested.
    private const int MaxIndent = 8;

    // The rows follow the title bar and frame (56), the summary (73) and the list padding (16).
    public static PreviewSize FitRows(int rows) => new(600, Math.Clamp(145 + rows * RowHeight, 340, 640));

    // Paths are display text only. Never resolve an archive name against the file system.
    public static Element Render(ListingItem[] items, string? more, Element header) =>
        Grid([GridSize.Star()], [GridSize.Auto, GridSize.Auto, GridSize.Star()],
            header,
            Border(null).Height(1).Background(Theme.DividerStroke).Grid(row: 1),
            ListView(-1, null, [
                .. items.Select(Row),
                .. more is null ? Array.Empty<Element>() : [More(more)]
            ])
                .ItemContainerStyle(RowStyle())
                .Set(list =>
                {
                    list.SelectionMode = ListViewSelectionMode.None;
                    list.Padding = new Thickness(12, 8, 12, 8);
                }).Grid(row: 2));

    private static Style RowStyle()
    {
        var style = new Style(typeof(ListViewItem));
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, (double)RowHeight));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 0, 12, 0)));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        return style;
    }

    // The rows are fixed for the lifetime of a preview. ZIP paths can repeat.
    private static Element Row(ListingItem item, int index)
    {
        var size = item.Size is { } bytes ? PreviewWindow.FormatSize(bytes) : null;
        var name = Strings.Format(item.IsFolder ? "FolderItem" : "FileItem", item.Name);
        return Line(item.Depth, item.IsFolder ? "\uE8B7" : Glyph(item.Name),
            item.IsFolder ? Theme.AccentText : Theme.SecondaryText, item.Name, Theme.PrimaryText, size)
            .AutomationName(size is null ? name : $"{name}, {size}")
            .HierarchyLevel(item.Depth + 1).ToolTip(item.Path).WithKey($"item-{index}");
    }

    private static Element More(string text) =>
        Line(0, "\uE712", Theme.SecondaryText, text, Theme.SecondaryText, null).AutomationName(text).WithKey("/more");

    private static GridElement Line(int depth, string glyph, ThemeRef glyphColor, string name, ThemeRef color, string? size) =>
        Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Star()],
            TextBlock(glyph).FontFamily("Segoe Fluent Icons").FontSize(16).Foreground(glyphColor)
                .AccessibilityView(AccessibilityView.Raw).VerticalAlignment(VerticalAlignment.Center)
                .Margin(left: Math.Min(depth, MaxIndent) * Indent),
            TextBlock(name).Foreground(color).MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis)
                .VerticalAlignment(VerticalAlignment.Center).Margin(12, 0, 16, 0).Grid(column: 1),
            size is null ? null : TextBlock(size).FontSize(12).Foreground(Theme.SecondaryText)
                .VerticalAlignment(VerticalAlignment.Center).Grid(column: 2)).Height(RowHeight);

    // Use the symbols that the title bar shows for these files.
    internal static string Glyph(string name)
    {
        var extension = System.IO.Path.GetExtension(name).ToLowerInvariant();
        return extension switch
        {
            ".svg" => "\uEB9F",
            ".pdf" => "\uEA90",
            ".zip" => "\uF012",
            ".csv" or ".tsv" => "\uE8A9",
            ".ttf" or ".otf" or ".ttc" or ".otc" or ".woff" or ".woff2" => "\uE8D2",
            _ when ImagePreviewHandler.Supports(extension) => "\uEB9F",
            _ when MediaPreviewHandler.IsAudio(extension) => "\uE8D6",
            _ when MediaPreviewHandler.IsVideo(extension) => "\uE714",
            _ when DocumentPreviewHandler.Supports(extension) => DocumentPreviewHandler.Glyph(extension),
            _ => "\uE7C3"
        };
    }
}
