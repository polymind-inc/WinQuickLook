using System.Threading;
using System.Threading.Tasks;

namespace WinQuickLook.Preview;

internal interface IPreviewHandler
{
    bool CanHandle(PreviewContext context);

    ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken);

    ValueTask<PreviewSession> CreateAsync(PreviewContext context, PreviewSession? current, CancellationToken cancellationToken) =>
        CreateAsync(context, cancellationToken);
}
