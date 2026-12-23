using System;
using System.IO;
using System.Threading;

namespace WinQuickLook.Preview;

// Never expose a directory mapping to WebView2. Resolve each permitted request
// under an unguessable, per-preview origin and return only the requested bytes.
internal sealed class HtmlAssets(string directory)
{
    private int _requests;
    private long _remaining = 32 * 1024 * 1024;

    public Uri BaseUri { get; } = new($"https://{Guid.NewGuid():N}.invalid/assets/");

    public (byte[] Bytes, string Mime)? Read(string url, bool stylesheet)
    {
        if (Interlocked.Increment(ref _requests) > 128 ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !BaseUri.IsBaseOf(uri) || uri.UserInfo.Length != 0 ||
            !Path.IsPathFullyQualified(directory) || Path.GetPathRoot(directory)?.Length != 3)
        {
            return null;
        }

        var relative = Uri.UnescapeDataString(uri.AbsolutePath[BaseUri.AbsolutePath.Length..]);
        var mime = Path.GetExtension(relative).ToLowerInvariant() switch
        {
            ".css" => "text/css",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            ".avif" => "image/avif",
            ".ico" => "image/x-icon",
            _ => null
        };

        if (mime is null || stylesheet != (mime == "text/css"))
        {
            return null;
        }

        try
        {
            var path = directory;
            if (new DriveInfo(path).DriveType == DriveType.Network)
            {
                return null;
            }

            foreach (var part in relative.Split('/'))
            {
                if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                    part.AsSpan().ContainsAny(Path.GetInvalidFileNameChars()))
                {
                    return null;
                }

                path = Path.Combine(path, part);
                if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                {
                    return null;
                }
            }

            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = stream.Length;
            if (length > 8 * 1024 * 1024 || Interlocked.Add(ref _remaining, -length) < 0)
            {
                return null;
            }

            var bytes = new byte[(int)length];
            stream.ReadExactly(bytes);
            return (bytes, mime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
