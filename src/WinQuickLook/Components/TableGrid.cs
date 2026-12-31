using System;
using System.Linq;

using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using Windows.System;

namespace WinQuickLook.Components;

[GenerateReactorWrapper(typeof(TableGrid), RegisterAssembly = false, AutoDiscover = false)]
internal partial record TableGridElement;

[GenerateReactorWrapper(typeof(TableCell), RegisterAssembly = false, AutoDiscover = false)]
internal partial record TableCellElement;

internal sealed partial class TableGrid : Grid
{
    private TableCell[]? _cells;

    public TableGrid() => TabFocusNavigation = KeyboardNavigationMode.Once;

    private Grid Layout => (Grid)Children[0];
    public int RowCount => Layout.RowDefinitions.Count;
    public int ColumnCount => Layout.ColumnDefinitions.Count;

    public TableCell CellAt(int row, int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, RowCount);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, ColumnCount);

        // Each preview builds a fixed rectangle of cells in row-major order, interspersed with grid lines.
        _cells ??= Layout.Children.OfType<TableCell>().ToArray();
        return _cells[row * ColumnCount + column];
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TableGridPeer(this);
}

internal sealed partial class TableCell : Grid
{
    public TableCell()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        FocusVisualMargin = new Thickness(-2);
        KeyDown += OnKeyDown;
    }

    public TableGrid Table => (TableGrid)((Grid)Parent).Parent;
    private string Value => ((TextBlock)Children[0]).Text;

    protected override AutomationPeer OnCreateAutomationPeer() => new TableCellPeer(this);

    private static void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        var cell = (TableCell)sender;
        if (args.Key == VirtualKey.Enter)
        {
            args.Handled = true;
            var details = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                Text = cell.Value,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 320,
                MaxHeight = 240
            };
            AutomationProperties.SetName(details, cell.Table.CellAt(0, GetColumn(cell)).Value);
            ScrollViewer.SetVerticalScrollBarVisibility(details, ScrollBarVisibility.Auto);
            new Flyout { Content = details }.ShowAt(cell);
            return;
        }

        var (row, column) = (GetRow(cell), GetColumn(cell));
        switch (args.Key)
        {
            case VirtualKey.Left: column--; break;
            case VirtualKey.Right: column++; break;
            case VirtualKey.Up: row--; break;
            case VirtualKey.Down: row++; break;
            default: return;
        }

        args.Handled = true;
        var table = cell.Table;
        if (row >= 0 && row < table.RowCount && column >= 0 && column < table.ColumnCount)
        {
            var target = table.CellAt(row, column);
            target.Focus(FocusState.Keyboard);
            target.StartBringIntoView();
        }
    }
}

internal sealed partial class TableGridPeer(TableGrid grid) : FrameworkElementAutomationPeer(grid), IGridProvider, ITableProvider
{
    private TableGrid Table => (TableGrid)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Table;

    protected override object GetPatternCore(PatternInterface pattern) =>
        pattern is PatternInterface.Grid or PatternInterface.Table ? this : base.GetPatternCore(pattern);

    public int RowCount => Table.RowCount;
    public int ColumnCount => Table.ColumnCount;
    public RowOrColumnMajor RowOrColumnMajor => RowOrColumnMajor.RowMajor;

    public IRawElementProviderSimple GetItem(int row, int column) =>
        ProviderFromPeer(CreatePeerForElement(Table.CellAt(row, column)));

    public IRawElementProviderSimple[] GetColumnHeaders() =>
        [.. Enumerable.Range(0, ColumnCount).Select(column => GetItem(0, column))];

    public IRawElementProviderSimple[] GetRowHeaders() => [];
}

internal sealed partial class TableCellPeer(TableCell cell) : FrameworkElementAutomationPeer(cell), IGridItemProvider, ITableItemProvider
{
    private TableCell Cell => (TableCell)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() =>
        Row == 0 ? AutomationControlType.HeaderItem : AutomationControlType.DataItem;

    protected override object GetPatternCore(PatternInterface pattern) =>
        pattern is PatternInterface.GridItem or PatternInterface.TableItem ? this : base.GetPatternCore(pattern);

    public int Row => Grid.GetRow(Cell);
    public int Column => Grid.GetColumn(Cell);
    public int RowSpan => 1;
    public int ColumnSpan => 1;
    public IRawElementProviderSimple ContainingGrid => ProviderFromPeer(CreatePeerForElement(Cell.Table));

    public IRawElementProviderSimple[] GetColumnHeaderItems() =>
        Row == 0 ? [] : [ProviderFromPeer(CreatePeerForElement(Cell.Table.CellAt(0, Column)))];

    public IRawElementProviderSimple[] GetRowHeaderItems() => [];
}
