using System;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Input;
using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

using WinQuickLook.Preview;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

// Reactor's Image(string) loads a URI. Bind the already decoded ImageSource directly.
[GenerateReactorWrapper(typeof(Image), RegisterAssembly = false, AutoDiscover = false, Include = ["Source"])]
internal partial record PreviewImageElement;

internal sealed class ImagePreview(ImageSource source, PreviewSize? preferredSize)
{
    private readonly ElementRef<ScrollViewer> _viewer = TypedElementRef.Create<ScrollViewer>();
    private readonly Checkerboard _picture = new();
    private double _baseScale = 1;
    private bool _fit = true;
    private event Action? ViewChanged;

    private Element Render(string name) =>
        PreviewHost.ZoomViewer(_picture.Render(PreviewImageElement.Image(source).AutomationName(name)
            .OnUnmountAdd(element => ((Image)element).Source = null)))
            .Ref(_viewer)
            .OnMountAdd(element =>
            {
                var viewer = (ScrollViewer)element;
                viewer.MinZoomFactor = 0.1f;
                viewer.MaxZoomFactor = 10;
                PreviewShortcuts.AddZoom(viewer, () => ZoomBy(1.25f), () => ZoomBy(0.8f), Fit);
            })
            .OnSizeChanged(OnSizeChanged)
            .ViewChanged(_ => ViewChanged?.Invoke());

    public static PreviewSession Create(PreviewContext context, ImageSource source, PreviewSize? size)
    {
        var preview = new ImagePreview(source, size);
        return new PreviewSession(context, () => preview.Render(context.Name), preview.ReleaseAsync)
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
            PreviewCommandBar.IconButton("\uE71F", "ZoomOut", () => ZoomBy(0.8f)),
            Button(TextBlock(percentage).FontSize(14).SemiBold().AutomationName(percentage), () => Zoom((float)(1 / _baseScale)))
                .SubtleButton().Padding(0).Size(68, 32).AutomationName(Strings.Get("OriginalSize")).ToolTip(Strings.Get("OriginalSize")),
            PreviewCommandBar.IconButton("\uE8A3", "ZoomIn", () => ZoomBy(1.25f)),
            PreviewCommandBar.Divider,
            PreviewCommandBar.IconButton("\uE9A6", "Fit", Fit));
    }

    private string Percentage => $"{_baseScale * (_viewer.Current?.ZoomFactor ?? 1) * 100:0.#}%";

    private Action Subscribe(Action changed)
    {
        ViewChanged += changed;
        return () => ViewChanged -= changed;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.NewSize.Width <= 0 || args.NewSize.Height <= 0)
        {
            return;
        }

        var viewer = (ScrollViewer)sender;
        if (preferredSize is not { } size)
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
                var scale = viewer.XamlRoot.RasterizationScale;
                // ScrollViewer cannot zoom below 10%. Scale the layout for very large images.
                _baseScale = Math.Min(1, fit * scale / viewer.MinZoomFactor);
                var layout = _baseScale / scale;
                _picture.Resize(size.Width * layout, size.Height * layout, Math.Min(1, fit / layout));
            }
        }

        if (_fit)
        {
            Fit();
        }

        ViewChanged?.Invoke();
    }

    private void Fit()
    {
        if (_viewer.Current is not { Content: FrameworkElement picture } viewer)
        {
            return;
        }

        var scale = Math.Min(viewer.ActualWidth / picture.Width, viewer.ActualHeight / picture.Height);
        Zoom((float)Math.Min(scale, 1));
        _fit = true;
    }

    private void ZoomBy(float ratio) => Zoom((_viewer.Current?.ZoomFactor ?? 1) * ratio);

    private void Zoom(float factor)
    {
        if (_viewer.Current is not { } viewer)
        {
            return;
        }

        _fit = false;
        factor = Math.Clamp(factor, viewer.MinZoomFactor, viewer.MaxZoomFactor);
        var ratio = factor / viewer.ZoomFactor;
        var x = (viewer.HorizontalOffset + Math.Min(viewer.ViewportWidth, viewer.ExtentWidth) / 2) * ratio - viewer.ViewportWidth / 2;
        var y = (viewer.VerticalOffset + Math.Min(viewer.ViewportHeight, viewer.ExtentHeight) / 2) * ratio - viewer.ViewportHeight / 2;
        viewer.ChangeView(Math.Max(0, x), Math.Max(0, y), factor, disableAnimation: true);
    }

    private ValueTask ReleaseAsync()
    {
        // The bitmap of an icon holds native memory.
        (source as IDisposable)?.Dispose();
        return ValueTask.CompletedTask;
    }
}
