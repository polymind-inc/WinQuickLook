using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using WinQuickLook.Preview;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal static class TablePreview
{
    private const int TableMargin = 16;
    private const int BorderWidth = 1;

    // The grid excludes its border, outside margin, window frame and title bar.
    internal static PreviewSize Fit(double width, double height)
    {
        const int inset = 2 * (TableMargin + BorderWidth);
        // Allow for the top window border so a short table does not scroll by one pixel.
        return new PreviewSize(Math.Ceiling(width) + inset + 16, Math.Ceiling(height) + inset + 57);
    }

    public static PreviewSession Create(PreviewContext context, DelimitedTable table, string detail)
    {
        PreviewSession? session = null;
        session = new PreviewSession(context, () => Render(context.Name, table, OnMeasured))
        {
            Glyph = "\uE8A9",
            Detail = detail
        };
        return session;

        // Use the natural size once. Later layout passes must respect manual resizing.
        void OnMeasured(object sender, SizeChangedEventArgs args)
        {
            var grid = (Grid)sender;
            grid.SizeChanged -= OnMeasured;
            if (session is not { PreferredSize: null })
            {
                return;
            }

            session.PreferredSize = Fit(args.NewSize.Width, args.NewSize.Height);
            grid.DispatcherQueue.TryEnqueue(session.Refresh);
        }
    }

    private static Element Render(string name, DelimitedTable table, SizeChangedEventHandler onMeasured)
    {
        var rows = table.Rows;
        var columns = rows.Max(row => row.Length);
        var stroke = Theme.Ref("SystemControlForegroundBaseLowBrush");
        var children = new List<Element>
        {
            Border(null).Background(Theme.Ref("ControlAltFillColorQuarternaryBrush")).Grid(columnSpan: columns)
        };
        // Leave the first data row unshaded so it contrasts with the header in dark mode.
        for (var row = 2; row < rows.Length; row += 2)
        {
            children.Add(Border(null).Background(Theme.ControlFill).Grid(row: row, columnSpan: columns));
        }

        // Share each grid line across the entire row or column.
        for (var column = 1; column < columns; column++)
        {
            children.Add(Border(null).Width(1).HorizontalAlignment(HorizontalAlignment.Left)
                .Background(stroke).Grid(column: column, rowSpan: rows.Length));
        }

        for (var row = 0; row < rows.Length; row++)
        {
            if (row > 0)
            {
                children.Add(Border(null).Height(1).VerticalAlignment(VerticalAlignment.Top)
                    .Background(stroke).Grid(row: row, columnSpan: columns));
            }

            // Pad short rows so every coordinate exposed to UI Automation has a focus target.
            for (var column = 0; column < columns; column++)
            {
                var value = column < rows[row].Length ? rows[row][column] : string.Empty;
                var cell = TextBlock(value).MinWidth(48).MaxWidth(280).MinHeight(20)
                    .TextWrapping(TextWrapping.Wrap).MaxLines(3).TextTrimming(TextTrimming.CharacterEllipsis)
                    .AccessibilityHidden().VerticalAlignment(VerticalAlignment.Center);
                children.Add(TableCellElement.TableCell(row == 0 ? cell.SemiBold().Margin(12, 10) : cell.Margin(12, 7))
                    .AutomationName(value).ToolTip(value).Grid(row: row, column: column));
            }
        }

        var grid = Grid([.. Enumerable.Repeat(GridSize.Auto, columns)], [.. rows.Select(_ => GridSize.Auto)], [.. children])
            .OnMountAdd(element => element.SizeChanged += onMeasured);
        var surface = TableGridElement.TableGrid(grid).AutomationName(name);
        return ScrollViewer(Border(surface).WithBorder(stroke, BorderWidth).Margin(TableMargin)
            .HorizontalAlignment(HorizontalAlignment.Left).VerticalAlignment(VerticalAlignment.Top))
            .HorizontalScrollMode(ScrollMode.Enabled)
            .Set(viewer => viewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto);
    }
}
