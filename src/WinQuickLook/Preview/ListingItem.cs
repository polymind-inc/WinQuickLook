using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WinQuickLook.Preview;

// One row of a folder or archive listing. Path is display text only.
internal sealed record ListingItem(string Name, string Path, bool IsFolder, long? Size, int Depth = 0)
{
    // Match File Explorer: ignore case and sort "2" before "10".
    private static readonly Comparer<string> s_names = Comparer<string>.Create((x, y) =>
        CultureInfo.CurrentCulture.CompareInfo.Compare(x, y, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering));

    // A trailing slash marks a folder.
    public static ListingItem[] FromFolder(IEnumerable<(string Name, long Size)> entries, int limit) =>
    [
        .. Sort(entries.Select(entry => entry.Name.EndsWith('/')
            ? new ListingItem(entry.Name[..^1], entry.Name[..^1], true, null)
            : new ListingItem(entry.Name, entry.Name, false, entry.Size))).Take(limit)
    ];

    public static ListingItem[] FromArchive(IEnumerable<(string Path, long? Size)> entries)
    {
        var items = new List<ListingItem>();
        AddLevel([.. entries.Select(entry => (Normalize(entry.Path), entry.Size))], 0, 0, items);
        return [.. items];
    }

    private static IOrderedEnumerable<ListingItem> Sort(IEnumerable<ListingItem> items) =>
        items.OrderByDescending(item => item.IsFolder).ThenBy(item => item.Name, s_names);

    private static string Normalize(string path) =>
        string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries)) + (path.EndsWith('/') ? "/" : "");

    // Every entry shares the path before start. A single archive path can contain thousands of
    // folders, so create rows only where the tree branches instead of a node for every segment.
    private static void AddLevel(List<(string Path, long? Size)> entries, int start, int depth, List<ListingItem> items)
    {
        var folders = new Dictionary<ListingItem, (List<(string Path, long? Size)> Children, int Start)>();
        var level = new List<ListingItem>();
        foreach (var group in entries.GroupBy(entry => Segment(entry.Path, start)))
        {
            var end = start + group.Key.Length;
            // A file can share its name with a directory or another file in the same archive.
            foreach (var entry in group.Where(entry => entry.Path.Length == end))
            {
                level.Add(new ListingItem(group.Key, entry.Path, false, entry.Size, depth));
            }

            if (!group.Any(entry => entry.Path.Length > end))
            {
                continue;
            }

            // The folder can have its own entry, which adds nothing to its children.
            end++;
            var children = group.Where(entry => entry.Path.Length > end).ToList();
            // Show folders that contain nothing but another folder as one row.
            while (children.Count > 0 && children[0].Path.IndexOf('/', end) is var next and >= 0 &&
                children.All(entry => string.CompareOrdinal(entry.Path, end, children[0].Path, end, next + 1 - end) == 0))
            {
                end = next + 1;
                children.RemoveAll(entry => entry.Path.Length == end);
            }

            var path = group.First(entry => entry.Path.Length >= end).Path[..(end - 1)];
            var folder = new ListingItem(path[start..], path, true, null, depth);
            level.Add(folder);
            folders.Add(folder, (children, end));
        }

        foreach (var item in Sort(level))
        {
            items.Add(item);
            if (folders.TryGetValue(item, out var folder))
            {
                AddLevel(folder.Children, folder.Start, depth + 1, items);
            }
        }
    }

    private static string Segment(string path, int start) =>
        path.IndexOf('/', start) is var end and >= 0 ? path[start..end] : path[start..];
}
