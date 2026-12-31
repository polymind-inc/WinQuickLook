using System;

using Microsoft.UI;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

using Windows.Foundation;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

// Shows through the transparent parts of the picture on top of it. The colors stay light in the
// dark theme because drawings with dark strokes usually assume a light page.
internal sealed class Checkerboard
{
    private const double CellSize = 8;

    private readonly SolidColorBrush _background = new(Colors.White);
    private readonly SolidColorBrush _stroke = new(ColorHelper.FromArgb(255, 0xDE, 0xDE, 0xDE));
    private readonly ElementRef<Grid> _grid = TypedElementRef.Create<Grid>();
    private readonly ElementRef<Path> _rows = TypedElementRef.Create<Path>();

    // WinUI has no tiled brush. Each row is a dashed line as thick as a cell.
    public Element Render(Element picture) =>
        Grid([GridSize.Star()], [GridSize.Star()],
            Path2D().Stroke(_stroke)
                .StrokeDashArray([1, 1]).HorizontalAlignment(HorizontalAlignment.Left)
                .VerticalAlignment(VerticalAlignment.Top).Ref(_rows),
            picture).Background(_background).Ref(_grid);

    // The cells zoom with the picture. The zoom that fits the window gives them their normal size
    // there, which also limits their number for large pictures.
    public void Resize(double width, double height, double fit)
    {
        if (_grid.Current is not { } grid || _rows.Current is not { } path)
        {
            return;
        }

        grid.Width = width;
        grid.Height = height;
        grid.Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) };

        var cell = CellSize / fit;
        var rows = new PathGeometry();
        for (var row = 0; row * cell < height; row++)
        {
            var y = (row + 0.5) * cell;
            rows.Figures.Add(new PathFigure
            {
                StartPoint = new Point(row % 2 * cell, y),
                IsFilled = false,
                Segments = { new LineSegment { Point = new Point(Math.Max(width, cell), y) } }
            });
        }

        path.StrokeThickness = cell;
        path.Data = rows;
    }
}
