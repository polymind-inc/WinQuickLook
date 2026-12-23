using System.Threading;
using System.Threading.Tasks;

using WinQuickLook.Components;

namespace WinQuickLook.Preview.Handlers;

// Last resort when the Shell cannot resolve an item or decode its thumbnail.
internal sealed class FileSystemHandler : IPreviewHandler
{
    public bool CanHandle(PreviewContext context) => true;

    public ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken) =>
        ValueTask.FromResult(new PreviewSession(context, () => FileSummary.Render(context, context.Path, null))
        {
            PreferredSize = PreviewSize.Summary
        });
}
