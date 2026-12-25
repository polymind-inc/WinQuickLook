using System;
using System.Threading.Tasks;

using Microsoft.UI;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

using WinQuickLook.Preview;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal sealed class ImagePreview
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly ScrollViewer _viewer = new()
    {
        HorizontalScrollMode = ScrollMode.Enabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalContentAlignment = HorizontalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center,
        ZoomMode = ZoomMode.Enabled,
        MinZoomFactor = 0.1f,
        MaxZoomFactor = 10
    };

    private readonly double _width;
    private readonly double _height;
    private TextBlock? _percentage;
    private double _baseScale = 1;
    private bool _fit = true;

    private ImagePreview(ImageSource source, double width, double height)
    {
        _width = width;
        _height = height;
        _image.Source = source;
        _viewer.Content = _image;
        _viewer.SizeChanged += OnSizeChanged;
        _viewer.ViewChanged += OnViewChanged;
        PreviewShortcuts.AddZoom(_viewer, () => Zoom(_viewer.ZoomFactor * 1.25f), () => Zoom(_viewer.ZoomFactor / 1.25f), Fit);
    }

    public static PreviewSession Create(PreviewContext context, ImageSource source, PreviewSize? size)
    {
        var preview = size is { Kind: PreviewSizeKind.Image } bitmap
            ? new ImagePreview(source, bitmap.Width, bitmap.Height)
            : new ImagePreview(source, 0, 0);
        if (source is SvgImageSource)
        {
            // Drawings usually assume a light page. Dark strokes disappear on the dark theme.
            preview._viewer.Background = new SolidColorBrush(Colors.White);
        }

        AutomationProperties.SetName(preview._image, context.Name);
        return new PreviewSession(context, () => XamlHost(() => preview._viewer), preview.ReleaseAsync)
        {
            Glyph = "\uEB9F",
            PreferredSize = size,
            Detail = preview._width == 0 ? "SVG" : $"{preview._width} × {preview._height}",
            Commands = preview.Commands
        };
    }

    private Element Commands() => HStack(4,
        ZoomButton("\uE71F", "ZoomOut", () => Zoom(_viewer.ZoomFactor / 1.25f)),
        Button(TextBlock(Percentage).FontSize(14).SemiBold().Set(label => _percentage = label), () => Zoom((float)(1 / _baseScale)))
            .SubtleButton().Padding(0).Size(68, 32).AutomationName(Strings.Get("OriginalSize")).ToolTip(Strings.Get("OriginalSize")),
        ZoomButton("\uE8A3", "ZoomIn", () => Zoom(_viewer.ZoomFactor * 1.25f)),
        PreviewCommandBar.Divider(),
        ZoomButton("\uE9A6", "Fit", Fit));

    private static Element ZoomButton(string glyph, string key, Action click) =>
        Button(Icon(FontIcon(glyph, fontSize: 14)), click)
            .SubtleButton().Padding(0).Size(34, 32)
            .AutomationName(Strings.Get(key)).ToolTip(PreviewShortcuts.ToolTip(key));

    private string Percentage => $"{_baseScale * _viewer.ZoomFactor * 100:0.#}%";

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (_percentage is { } label)
        {
            label.Text = Percentage;
            AutomationProperties.SetName(label, label.Text);
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.NewSize.Width <= 0 || args.NewSize.Height <= 0)
        {
            return;
        }

        if (_width == 0)
        {
            // SVG documents can have only a viewBox and no intrinsic size.
            _image.Width = args.NewSize.Width;
            _image.Height = args.NewSize.Height;
        }
        else
        {
            var scale = _viewer.XamlRoot.RasterizationScale;
            // ScrollViewer cannot zoom below 10%. Scale the layout for very large images.
            var fit = Math.Min(args.NewSize.Width / _width, args.NewSize.Height / _height) * scale;
            _baseScale = Math.Min(1, fit / _viewer.MinZoomFactor);
            _image.Width = _width / scale * _baseScale;
            _image.Height = _height / scale * _baseScale;
        }

        if (_fit)
        {
            Fit();
        }
    }

    private void Fit()
    {
        var scale = Math.Min(_viewer.ActualWidth / _image.Width, _viewer.ActualHeight / _image.Height);
        Zoom((float)Math.Min(scale, 1));
        _fit = true;
    }

    private void Zoom(float factor)
    {
        _fit = false;
        factor = Math.Clamp(factor, _viewer.MinZoomFactor, _viewer.MaxZoomFactor);
        var ratio = factor / _viewer.ZoomFactor;
        var x = (_viewer.HorizontalOffset + Math.Min(_viewer.ViewportWidth, _viewer.ExtentWidth) / 2) * ratio - _viewer.ViewportWidth / 2;
        var y = (_viewer.VerticalOffset + Math.Min(_viewer.ViewportHeight, _viewer.ExtentHeight) / 2) * ratio - _viewer.ViewportHeight / 2;
        _viewer.ChangeView(Math.Max(0, x), Math.Max(0, y), factor, disableAnimation: true);
    }

    private ValueTask ReleaseAsync()
    {
        _viewer.SizeChanged -= OnSizeChanged;
        _viewer.ViewChanged -= OnViewChanged;
        _percentage = null;
        _image.Source = null;
        return ValueTask.CompletedTask;
    }
}
