using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace WinQuickLook.Preview.Handlers;

internal sealed class DirectoryPreviewHandler : IPreviewHandler
{
    private const int MaxItems = 10000;

    public bool CanHandle(PreviewContext context) => context.IsDirectory;

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        var count = await Task.Run(() => CountItems(context.Path, cancellationToken), cancellationToken);
        var label = count switch
        {
            null => null,
            1 => Strings.Get("OneItem"),
            > MaxItems => Strings.Format("MoreItems", MaxItems),
            _ => Strings.Format("Items", count.Value)
        };

        return await FilePreviewHandler.CreateSummaryAsync(context, label, cancellationToken);
    }

    internal static int? CountItems(string path, CancellationToken cancellationToken)
    {
        try
        {
            var count = 0;

            foreach (var _ in Directory.EnumerateFileSystemEntries(path))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (++count > MaxItems)
                {
                    break;
                }
            }

            return count;
        }
        catch (System.UnauthorizedAccessException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
