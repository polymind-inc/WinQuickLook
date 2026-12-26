using System;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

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

    private readonly Checkerboard _picture;
    private readonly PreviewSize? _size;
    private readonly ImageSource _source;
    private double _baseScale = 1;
    private bool _fit = true;

    private ImagePreview(ImageSource source, PreviewSize? size)
    {
        _size = size;
        _source = source;
        _image.Source = source;
        _picture = new Checkerboard(_image);
        _viewer.Content = _picture;
        _viewer.SizeChanged += OnSizeChanged;
        PreviewShortcuts.AddZoom(_viewer, () => Zoom(_viewer.ZoomFactor * 1.25f), () => Zoom(_viewer.ZoomFactor / 1.25f), Fit);
    }

    public static PreviewSession Create(PreviewContext context, ImageSource source, PreviewSize? size)
    {
        var preview = new ImagePreview(source, size);
        AutomationProperties.SetName(preview._image, context.Name);
        return new PreviewSession(context, () => XamlHost(() => preview._viewer), preview.ReleaseAsync)
        {
            Glyph = "\uEB9F",
            PreferredSize = size,
            Detail = size is { Kind: PreviewSizeKind.Image } bitmap ? $"{bitmap.Width} × {bitmap.Height}" : "SVG",
            Commands = preview.UseCommands
        };
    }

    private Element UseCommands(RenderContext context)
    {
        var percentage = context.UseExternalStore(Subscribe, () => Percentage);
        return HStack(4,
            ZoomButton("\uE71F", "ZoomOut", () => Zoom(_viewer.ZoomFactor / 1.25f)),
            Button(TextBlock(percentage).FontSize(14).SemiBold().AutomationName(percentage), () => Zoom((float)(1 / _baseScale)))
                .SubtleButton().Padding(0).Size(68, 32).AutomationName(Strings.Get("OriginalSize")).ToolTip(Strings.Get("OriginalSize")),
            ZoomButton("\uE8A3", "ZoomIn", () => Zoom(_viewer.ZoomFactor * 1.25f)),
            PreviewCommandBar.Divider(),
            ZoomButton("\uE9A6", "Fit", Fit));
    }

    private static Element ZoomButton(string glyph, string key, Action click) =>
        Button(Icon(FontIcon(glyph, fontSize: 14)), click)
            .SubtleButton().Padding(0).Size(34, 32)
            .AutomationName(Strings.Get(key)).ToolTip(PreviewShortcuts.ToolTip(key));

    private string Percentage => $"{_baseScale * _viewer.ZoomFactor * 100:0.#}%";

    private Action Subscribe(Action changed)
    {
        void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs args) => changed();
        // A resize can change the base scale without changing the viewer's zoom.
        void OnResized(object sender, SizeChangedEventArgs args) => changed();

        _viewer.ViewChanged += OnViewChanged;
        _viewer.SizeChanged += OnResized;
        return () =>
        {
            _viewer.ViewChanged -= OnViewChanged;
            _viewer.SizeChanged -= OnResized;
        };
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.NewSize.Width <= 0 || args.NewSize.Height <= 0)
        {
            return;
        }

        if (_size is not { } size)
        {
            // An SVG file may not state its size.
            _picture.Resize(args.NewSize.Width, args.NewSize.Height, 1);
        }
        else
        {
            var fit = Math.Min(args.NewSize.Width / size.Width, args.NewSize.Height / size.Height);
            if (size.Kind != PreviewSizeKind.Image)
            {
                // A drawing has no pixels, so 100% fills the window.
                _picture.Resize(size.Width * fit, size.Height * fit, 1);
            }
            else
            {
                var scale = _viewer.XamlRoot.RasterizationScale;
                // ScrollViewer cannot zoom below 10%. Scale the layout for very large images.
                _baseScale = Math.Min(1, fit * scale / _viewer.MinZoomFactor);
                var layout = _baseScale / scale;
                _picture.Resize(size.Width * layout, size.Height * layout, Math.Min(1, fit / layout));
            }
        }

        if (_fit)
        {
            Fit();
        }
    }

    private void Fit()
    {
        var scale = Math.Min(_viewer.ActualWidth / _picture.Width, _viewer.ActualHeight / _picture.Height);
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
        _image.Source = null;
        // The bitmap of an icon holds native memory.
        (_source as IDisposable)?.Dispose();
        return ValueTask.CompletedTask;
    }
}
