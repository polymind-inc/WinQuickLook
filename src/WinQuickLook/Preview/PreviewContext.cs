using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Windows.Storage.Streams;

using WinQuickLook.Shell;

namespace WinQuickLook.Preview;

internal sealed record PreviewContext(string Path, long? Size, DateTime Created, DateTime Modified)
{
    // Allow a replacement to open while one cancelled read is still blocked in the OS.
    private static readonly SemaphoreSlim s_openSlots = new(2, 2);

    public bool IsDirectory => Size is null;

    public string Name => DisplayName(Path);

    public static string DisplayName(string path) =>
        System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;

    public string Extension => System.IO.Path.GetExtension(Path);

    public bool CanProbe => !IsDirectory &&
        Extension.ToLowerInvariant() is not (".exe" or ".dll" or ".lnk" or ".url" or ".html" or ".htm" or ".xhtml");

    public string? DefaultApp { get; private init; }

    // Opening a file can block on a network share or cloud provider even with
    // FileOptions.Asynchronous. Inspect the same handle the decoder will use.
    public async Task<IRandomAccessStream> OpenRandomAccessAsync(CancellationToken token, Action<Stream>? readHeader = null)
    {
        await s_openSlots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(Open, token).ConfigureAwait(false);
        }
        finally
        {
            s_openSlots.Release();
        }

        IRandomAccessStream Open()
        {
            var file = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                4096, FileOptions.Asynchronous);
            try
            {
                token.ThrowIfCancellationRequested();
                if (readHeader is not null)
                {
                    readHeader(file);
                    token.ThrowIfCancellationRequested();
                    file.Position = 0;
                }

                return file.AsRandomAccessStream();
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }
    }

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
