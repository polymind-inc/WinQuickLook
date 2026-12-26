using System;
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

    public ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken) =>
        CreateSummaryAsync(context, null, cancellationToken);

    internal static async ValueTask<PreviewSession> CreateSummaryAsync(PreviewContext context, string? detail, CancellationToken cancellationToken)
    {
        IStorageItemProperties item = context.IsDirectory
            ? await StorageFolder.GetFolderFromPathAsync(context.Path).AsTask(cancellationToken)
            : await StorageFile.GetFileFromPathAsync(context.Path).AsTask(cancellationToken);

        var type = detail is null ? item.DisplayType : $"{item.DisplayType} · {detail}";

        using var thumbnail = await item.GetThumbnailAsync(ThumbnailMode.SingleItem, 192, ThumbnailOptions.UseCurrentScale)
            .AsTask(cancellationToken);

        BitmapImage? image = null;

        if (thumbnail is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            image = new BitmapImage();
            await image.SetSourceAsync(thumbnail).AsTask(cancellationToken);
        }

        return new PreviewSession(context, () => FileSummary.Render(context, type, image))
        {
            PreferredSize = PreviewSize.Summary,
            Detail = detail
        };
    }
}
