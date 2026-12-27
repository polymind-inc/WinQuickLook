using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Xaml.Media.Imaging;

using Windows.Storage;
using Windows.Storage.FileProperties;

using WinQuickLook.Components;

namespace WinQuickLook.Preview.Handlers;

internal sealed class FilePreviewHandler : IPreviewHandler
{
    public bool CanHandle(PreviewContext context) => !context.IsDirectory;

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        var (type, image) = await ReadSummaryAsync(context, cancellationToken);
        return CreateSummary(context, type, image);
    }

    // Keep the warning even when the Shell cannot supply a display type or thumbnail.
    internal static PreviewSession CreateSummary(PreviewContext context, string? type = null, BitmapImage? image = null)
    {
        var unreadable = !context.IsDirectory && ZipPreviewHandler.Supports(context.Extension);
        return new PreviewSession(context, () => unreadable
            ? FileSummary.RenderWarning(context, type, image, Strings.Get("ArchiveUnavailable"))
            : FileSummary.Render(context, type, image))
        {
            PreferredSize = unreadable ? PreviewSize.Warning : PreviewSize.Summary
        };
    }

    // Lists appear before their type and thumbnail, which come from the Shell.
    internal static async Task LoadSummaryAsync(PreviewSession session, Action<string, BitmapImage?> apply, CancellationToken token)
    {
        try
        {
            var (type, image) = await ReadSummaryAsync(session.Context, token);
            token.ThrowIfCancellationRequested();
            apply(type, image);
            session.Refresh();
        }
        catch (Exception ex)
        {
            // Keep the icon and file-system metadata if the Shell is unavailable.
            Debug.WriteLine(ex);
        }
    }

    internal static async Task<(string Type, BitmapImage? Image)> ReadSummaryAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        IStorageItemProperties item = context.IsDirectory
            ? await StorageFolder.GetFolderFromPathAsync(context.Path).AsTask(cancellationToken)
            : await StorageFile.GetFileFromPathAsync(context.Path).AsTask(cancellationToken);

        // Generating a new folder thumbnail can trigger a second scan of its children.
        var options = ThumbnailOptions.UseCurrentScale;
        if (context.IsDirectory)
        {
            options |= ThumbnailOptions.ReturnOnlyIfCached;
        }

        using var thumbnail = await item.GetThumbnailAsync(ThumbnailMode.SingleItem, 192, options)
            .AsTask(cancellationToken);

        BitmapImage? image = null;

        if (thumbnail is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            image = new BitmapImage();
            await image.SetSourceAsync(thumbnail).AsTask(cancellationToken);
        }

        return (item.DisplayType, image);
    }
}
