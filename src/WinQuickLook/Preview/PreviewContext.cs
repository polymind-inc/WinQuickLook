using System;
using System.IO;

using WinQuickLook.Shell;

namespace WinQuickLook.Preview;

internal sealed record PreviewContext(string Path, long? Size, DateTime Created, DateTime Modified)
{
    public bool IsDirectory => Size is null;

    public string Name => DisplayName(Path);

    public static string DisplayName(string path) =>
        System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;

    public string Extension => System.IO.Path.GetExtension(Path);

    public bool CanProbe => !IsDirectory &&
        Extension.ToLowerInvariant() is not (".exe" or ".dll" or ".lnk" or ".url" or ".html" or ".htm" or ".xhtml");

    public string? DefaultApp { get; private init; }

    public static PreviewContext Read(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.Directory))
        {
            var folder = new DirectoryInfo(path);
            return new PreviewContext(path, null, folder.CreationTime, folder.LastWriteTime);
        }

        var file = new FileInfo(path);
        return new PreviewContext(path, file.Length, file.CreationTime, file.LastWriteTime)
        {
            DefaultApp = AssociationService.GetDefaultApp(file.Extension)
        };
    }
}
