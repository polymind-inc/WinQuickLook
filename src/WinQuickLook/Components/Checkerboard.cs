using System;

using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

using Windows.Foundation;

namespace WinQuickLook.Components;

// Shows through the transparent parts of the picture on top of it. The colors stay light in the
// dark theme because drawings with dark strokes usually assume a light page.
internal sealed partial class Checkerboard : Grid
{
    private const double CellSize = 8;

    // WinUI has no tiled brush. Each row is a dashed line as thick as a cell.
    private readonly Path _rows = new()
    {
        Stroke = new SolidColorBrush(ColorHelper.FromArgb(255, 0xDE, 0xDE, 0xDE)),
        StrokeDashArray = [1, 1],
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top
    };

    public Checkerboard(UIElement picture)
    {
        Background = new SolidColorBrush(Colors.White);
        Children.Add(_rows);
        Children.Add(picture);
    }

    // The cells zoom with the picture. The zoom that fits the window gives them their normal size
    // there, which also limits their number for large pictures.
    public void Resize(double width, double height, double fit)
    {
        Width = width;
        Height = height;
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) };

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

        _rows.StrokeThickness = cell;
        _rows.Data = rows;
    }
}
