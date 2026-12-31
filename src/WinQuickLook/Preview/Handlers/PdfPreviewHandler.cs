using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Input;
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
        var stream = await context.OpenRandomAccessAsync(cancellationToken);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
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

    private sealed class PdfViewer(PdfDocument document)
    {
        private static readonly BorderElement s_sheet = Border(null).Margin(24, 16, 24, 24).Center()
            .OnMountAdd(element => element.Shadow = new ThemeShadow())
            .OnUnmountAdd(element => element.Shadow = null)
            .Translation(0, 0, 16);

        private readonly ElementRef<ScrollViewer> _viewer = TypedElementRef.Create<ScrollViewer>();
        private readonly CancellationTokenSource _lifetime = new();
        private BitmapImage? _bitmap;
        private event Action? PageChanged;
        private string? _error;
        private int _index;
        private bool _busy;

        public Element Content()
        {
            var image = Memo(context =>
            {
                var (bitmap, label) = context.UseExternalStore(Subscribe, () => (_bitmap, Counter));
                return PreviewImageElement.Image(bitmap).AutomationName($"PDF {label}");
            });
            var page = Grid([GridSize.Star()], [GridSize.Star()], s_sheet with { Child = image });
            var viewer = PreviewHost.ZoomViewer(page).Ref(_viewer)
                .OnMountAdd(element =>
                {
                    PreviewShortcuts.Add(element, VirtualKey.PageUp, () => ChangePage(-1));
                    PreviewShortcuts.Add(element, VirtualKey.PageDown, () => ChangePage(1));
                    PreviewShortcuts.AddZoom(element, () => Zoom(1.25f), () => Zoom(0.8f), () => _viewer.Current?.ChangeView(0, 0, 1));
                })
                .OnSizeChanged((sender, args) =>
                {
                    if (sender is ScrollViewer { Content: Grid grid })
                    {
                        grid.Width = args.NewSize.Width;
                        grid.Height = args.NewSize.Height;
                    }
                });
            return Border(viewer).Background(Theme.Ref("SolidBackgroundFillColorSecondaryBrush"));
        }

        public Element UseCommands(RenderContext context)
        {
            var (index, label) = context.UseExternalStore(Subscribe, () => (_index, _error ?? Counter));
            var announce = context.UseAnnounce();
            context.UseEffect(() => announce.Announce(label), label);

            return HStack(4,
                PreviewCommandBar.IconButton("\uE76B", "PreviousPage", () => ChangePage(-1))
                    .IsEnabled(index > 0),
                Grid([GridSize.Star()], [GridSize.Star()],
                    TextBlock(label).AutomationName(label).FontSize(14).SemiBold().Margin(6, 6), announce.Region),
                PreviewCommandBar.IconButton("\uE76C", "NextPage", () => ChangePage(1))
                    .IsEnabled(index + 1 < document.PageCount),
                PreviewCommandBar.Divider,
                PreviewCommandBar.IconButton("\uE71F", "ZoomOut", () => Zoom(0.8f)),
                PreviewCommandBar.IconButton("\uE8A3", "ZoomIn", () => Zoom(1.25f)));
        }

        private Action Subscribe(Action changed)
        {
            PageChanged += changed;
            return () => PageChanged -= changed;
        }

        private string Counter => $"{_index + 1} / {document.PageCount}";

        private void Zoom(float factor)
        {
            if (_viewer.Current is { } viewer)
            {
                viewer.ChangeView(null, null, Math.Clamp(viewer.ZoomFactor * factor, 1, 5));
            }
        }

        private async void ChangePage(int delta)
        {
            if (_busy || _lifetime.IsCancellationRequested || _index + delta < 0 || _index + delta >= document.PageCount)
            {
                return;
            }

            _busy = true;

            try
            {
                await RenderAsync(_index + delta, _lifetime.Token);
                _viewer.Current?.ChangeView(0, 0, 1, true);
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
            using var page = document.GetPage((uint)index);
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
            _bitmap = bitmap;
            _index = index;
            // The rendered page already accounts for cropping and rotation.
            return new PreviewSize(bitmap.PixelWidth, bitmap.PixelHeight, PreviewSizeKind.AspectRatio);
        }

        public void Close()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            _bitmap = null;
        }
    }
}
