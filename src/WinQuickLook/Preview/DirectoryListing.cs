using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WinQuickLook.Preview;

internal sealed record DirectoryListing(ListingItem[] Items, Task<int?> Count)
{
    internal const int MaxNames = 64;
    internal const int MaxItems = 10000;

    // Sorting needs every name. Fall back to the first ones if a folder takes longer than this to read.
    private static readonly TimeSpan s_sortDelay = TimeSpan.FromMilliseconds(120);

    public static Task<DirectoryListing> ReadAsync(string path, CancellationToken token) =>
        ReadAsync(Enumerate(path), token);

    // Publish a full sample without waiting for the rest of a large directory.
    // Only the worker owns the enumerator, even if the user closes the preview during MoveNext.
    internal static async Task<DirectoryListing> ReadAsync(IEnumerable<(string Name, long Size)> entries, CancellationToken token)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sample = new List<(string, long)>(MaxNames);
        var rest = new List<(string, long)>();
        var count = Task.Run<int?>(() =>
        {
            try
            {
                var total = 0;
                foreach (var entry in entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (++total > MaxItems)
                    {
                        break;
                    }

                    (total <= MaxNames ? sample : rest).Add(entry);
                    if (total == MaxNames)
                    {
                        // No further writes to the sample. Even the next MoveNext may block.
                        ready.SetResult();
                    }
                }

                return total;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                return null;
            }
        }, token);

        var first = await Task.WhenAny(ready.Task, count).WaitAsync(token);
        await first;
        if (!count.IsCompleted)
        {
            await Task.WhenAny(count, Task.Delay(s_sortDelay, token));
        }

        token.ThrowIfCancellationRequested();
        // The worker still writes to the rest until the count completes.
        var known = count.IsCompletedSuccessfully ? sample.Concat(rest) : sample;
        var items = await Task.Run(() => ListingItem.FromFolder(known, MaxNames), token);
        return new DirectoryListing(items, count);
    }

    private static IEnumerable<(string Name, long Size)> Enumerate(string path)
    {
        // The constructor opens the folder, so leave it to the worker. The entry already holds the attributes and size.
        var entries = new FileSystemEnumerable<(string, long)>(path, (ref FileSystemEntry entry) => entry.IsDirectory
            ? (string.Concat(entry.FileName, "/"), 0)
            : (entry.FileName.ToString(), entry.Length),
            new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false });
        foreach (var entry in entries)
        {
            yield return entry;
        }
    }
}
