using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Xaml.Media.Imaging;

using WinQuickLook.Components;

namespace WinQuickLook.Preview.Handlers;

internal sealed class DirectoryPreviewHandler : IPreviewHandler
{
    public bool CanHandle(PreviewContext context) => context.IsDirectory;

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        // The request token covers loading. Counting can outlive it, until this session is replaced.
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = lifetime.Token;
        try
        {
            var listing = await DirectoryListing.ReadAsync(context.Path, token);
            var items = listing.Items;
            var counted = listing.Count.IsCompletedSuccessfully;
            var label = Strings.Format("FirstItems", items.Length);
            string? more = null;
            if (counted)
            {
                (label, more) = Describe(await listing.Count, items.Length);
            }

            // Nothing could be read, which differs from an empty folder.
            var unavailable = counted && items.Length == 0 && await listing.Count is null;
            string? type = null;
            BitmapImage? image = null;

            var session = new PreviewSession(context, () =>
            {
                if (items.Length > 0)
                {
                    return FileList.Render(items, more, FileSummary.RenderHeader(context, type, image));
                }

                return unavailable
                    ? FileSummary.RenderWarning(context, type, image, label)
                    : FileSummary.Render(context, type is null ? label : $"{type} · {label}", image);
            }, Release)
            {
                Detail = label,
                PreferredSize = unavailable ? PreviewSize.Warning
                    : items.Length == 0 ? PreviewSize.Summary
                    : FileList.FitRows(items.Length + (more is null ? 0 : 1))
            };

            _ = FilePreviewHandler.LoadSummaryAsync(session, (name, thumbnail) => (type, image) = (name, thumbnail), token);
            if (!counted)
            {
                _ = FinishCountAsync();
            }

            return session;

            async Task FinishCountAsync()
            {
                try
                {
                    var count = await listing.Count.WaitAsync(token);
                    token.ThrowIfCancellationRequested();
                    (label, more) = Describe(count, items.Length);
                    session.Detail = label;
                    session.Refresh();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                }
            }
        }
        catch
        {
            await Release();
            throw;
        }

        ValueTask Release()
        {
            lifetime.Cancel();
            lifetime.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    // The last row tells the user when the list is incomplete.
    private static (string Label, string? More) Describe(int? count, int shown) => count switch
    {
        null when shown > 0 => (Strings.Format("FirstItems", shown), Strings.Get("OtherEntries")),
        null => (Strings.Get("FolderUnavailable"), null),
        1 => (Strings.Get("OneItem"), null),
        > DirectoryListing.MaxItems => (Strings.Format("MoreItems", DirectoryListing.MaxItems), Strings.Get("OtherEntries")),
        _ => (Strings.Format("Items", count.Value), count > shown ? Strings.Format("MoreEntries", count.Value - shown) : null)
    };
}
