using System;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

using Windows.Data.Pdf;
using Windows.Storage.Streams;
using Windows.System;

using WinQuickLook.Components;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Preview.Handlers;

internal sealed class PdfPreviewHandler : IPreviewHandler
{
    public bool CanHandle(PreviewContext context) => !context.IsDirectory &&
        context.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        var stream = File.Open(context.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)
            .AsRandomAccessStream();

        try
        {
            var document = await PdfDocument.LoadFromStreamAsync(stream).AsTask(cancellationToken);
            var viewer = new PdfViewer(document);
            var firstPage = await viewer.RenderAsync(0, cancellationToken);

            return new PreviewSession(context, viewer.Content, () =>
            {
                viewer.Close();
                stream.Dispose();
                return ValueTask.CompletedTask;
            })
            { Glyph = "\uEA90", Detail = "PDF", Commands = viewer.UseCommands, PreferredSize = firstPage };
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private sealed class PdfViewer
    {
        private readonly PdfDocument _document;
        private readonly Image _image = new() { Stretch = Stretch.Uniform };
        private readonly ScrollViewer _viewer = new()
        {
            ZoomMode = ZoomMode.Enabled,
            HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center,
            VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
            HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        private readonly CancellationTokenSource _lifetime = new();
        private event Action? PageChanged;
        private string? _error;
        private int _index;
        private bool _busy;

        public PdfViewer(PdfDocument document)
        {
            _document = document;
            PreviewShortcuts.Add(_viewer, VirtualKey.PageUp, () => ChangePage(-1));
            PreviewShortcuts.Add(_viewer, VirtualKey.PageDown, () => ChangePage(1));
            PreviewShortcuts.AddZoom(_viewer, () => Zoom(1.25f), () => Zoom(0.8f), () => _viewer.ChangeView(0, 0, 1));
            var sheet = new Border
            {
                Child = _image,
                Margin = new Microsoft.UI.Xaml.Thickness(24, 16, 24, 24),
                HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center,
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
                Shadow = new ThemeShadow(),
                Translation = new Vector3(0, 0, 16)
            };
            var page = new Grid { Children = { sheet } };
            _viewer.Content = page;
            _viewer.SizeChanged += (_, args) =>
            {
                page.Width = args.NewSize.Width;
                page.Height = args.NewSize.Height;
            };
        }

        public Element Content() => Border(XamlHost(() => _viewer)).Background(Theme.Ref("SolidBackgroundFillColorSecondaryBrush"));

        public Element UseCommands(RenderContext context)
        {
            var (index, label) = context.UseExternalStore(Subscribe, () => (_index, _error ?? Counter));
            var announce = context.UseAnnounce();
            context.UseEffect(() => announce.Announce(label), label);

            return HStack(4,
                Button(Icon(FontIcon("\uE76B", fontSize: 14)), () => ChangePage(-1)).SubtleButton().Padding(0).Size(34, 32)
                    .AutomationName(Strings.Get("PreviousPage")).ToolTip(Strings.Get("PreviousPage") + " (Page Up)")
                    .IsEnabled(index > 0),
                Grid([GridSize.Star()], [GridSize.Star()],
                    TextBlock(label).AutomationName(label).FontSize(14).SemiBold().Margin(6, 6), announce.Region),
                Button(Icon(FontIcon("\uE76C", fontSize: 14)), () => ChangePage(1)).SubtleButton().Padding(0).Size(34, 32)
                    .AutomationName(Strings.Get("NextPage")).ToolTip(Strings.Get("NextPage") + " (Page Down)")
                    .IsEnabled(index + 1 < _document.PageCount),
                PreviewCommandBar.Divider(),
                ZoomButton("\uE71F", "ZoomOut", 0.8f),
                ZoomButton("\uE8A3", "ZoomIn", 1.25f));
        }

        private Action Subscribe(Action changed)
        {
            PageChanged += changed;
            return () => PageChanged -= changed;
        }

        private string Counter => $"{_index + 1} / {_document.PageCount}";

        private Element ZoomButton(string glyph, string key, float factor) =>
            Button(Icon(FontIcon(glyph, fontSize: 14)), () => Zoom(factor))
                .SubtleButton().Padding(0).Size(34, 32).AutomationName(Strings.Get(key)).ToolTip(PreviewShortcuts.ToolTip(key));

        private void Zoom(float factor) => _viewer.ChangeView(null, null, Math.Clamp(_viewer.ZoomFactor * factor, 1, 5));

        private async void ChangePage(int delta)
        {
            if (_busy || _lifetime.IsCancellationRequested || _index + delta < 0 || _index + delta >= _document.PageCount)
            {
                return;
            }

            _busy = true;

            try
            {
                await RenderAsync(_index + delta, _lifetime.Token);
                _viewer.ChangeView(0, 0, 1, true);
                _error = null;
            }
            catch (Exception)
            {
                if (!_lifetime.IsCancellationRequested)
                {
                    _error = Strings.Get("PageError");
                }
            }
            finally
            {
                _busy = false;
                PageChanged?.Invoke();
            }
        }

        public async Task<PreviewSize> RenderAsync(int index, CancellationToken token)
        {
            using var page = _document.GetPage((uint)index);
            using var output = new InMemoryRandomAccessStream();
            var options = new PdfPageRenderOptions();
            if (page.Size.Width >= page.Size.Height)
            {
                options.DestinationWidth = 2048;
            }
            else
            {
                options.DestinationHeight = 2048;
            }

            await page.RenderToStreamAsync(output, options).AsTask(token);
            output.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(output).AsTask(token);
            token.ThrowIfCancellationRequested();
            _image.Source = bitmap;
            _index = index;
            AutomationProperties.SetName(_image, $"PDF {Counter}");
            // The rendered page already accounts for cropping and rotation.
            return new PreviewSize(bitmap.PixelWidth, bitmap.PixelHeight, PreviewSizeKind.AspectRatio);
        }

        public void Close()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            _image.Source = null;
        }
    }
}
