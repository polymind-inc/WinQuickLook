using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Xaml.Media.Imaging;

using WinQuickLook.Components;

namespace WinQuickLook.Preview.Handlers;

internal sealed class SvgPreviewHandler : IPreviewHandler
{
    public bool CanHandle(PreviewContext context) => !context.IsDirectory &&
        context.Extension.Equals(".svg", StringComparison.OrdinalIgnoreCase);

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        using var stream = File.Open(context.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var input = stream.AsRandomAccessStream();
        var source = new SvgImageSource();
        var status = await source.SetSourceAsync(input).AsTask(cancellationToken);

        if (status != SvgImageSourceLoadStatus.Success)
        {
            throw new InvalidDataException(status.ToString());
        }

        return ImagePreview.Create(context, source);
    }
}
