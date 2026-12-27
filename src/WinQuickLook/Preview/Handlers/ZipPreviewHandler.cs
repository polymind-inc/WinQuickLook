using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Xaml.Media.Imaging;

using WinQuickLook.Components;

namespace WinQuickLook.Preview.Handlers;

internal sealed class ZipPreviewHandler : IPreviewHandler
{
    public static bool Supports(string extension) => extension.Equals(".zip", StringComparison.OrdinalIgnoreCase);

    public bool CanHandle(PreviewContext context) => !context.IsDirectory && Supports(context.Extension);

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        // Even an empty archive needs an end record. A zero-byte file would pass the text probe.
        if (context.Size == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return FilePreviewHandler.CreateSummary(context);
        }

        var (items, shown, count) = await Task.Run(async () =>
        {
            var (entries, total) = await ZipDirectory.ReadAsync(context.Path, cancellationToken);
            return (ListingItem.FromArchive(entries), entries.Length, total);
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        var detail = count == 1 ? Strings.Get("OneItem") : Strings.Format("Items", count);
        var more = shown < count ? Strings.Format("MoreEntries", count - shown) : null;
        string? type = null;
        BitmapImage? image = null;

        // Closing the preview cancels a thumbnail that is still loading.
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var session = new PreviewSession(context, () => items.Length == 0
            ? FileSummary.Render(context, type is null ? detail : $"{type} · {detail}", image)
            : FileList.Render(items, more, FileSummary.RenderHeader(context, type, image)), () =>
            {
                lifetime.Cancel();
                lifetime.Dispose();
                return ValueTask.CompletedTask;
            })
        {
            PreferredSize = items.Length == 0
                ? PreviewSize.Summary
                : FileList.FitRows(items.Length + (more is null ? 0 : 1)),
            Glyph = "\uF012",
            Detail = detail
        };

        _ = FilePreviewHandler.LoadSummaryAsync(session, (name, thumbnail) => (type, image) = (name, thumbnail), lifetime.Token);
        return session;
    }
}
