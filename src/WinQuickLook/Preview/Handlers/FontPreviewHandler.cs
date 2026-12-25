using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using WinQuickLook.Components;

namespace WinQuickLook.Preview.Handlers;

// The font previewer in Windows can paint black bars instead of text.
internal sealed class FontPreviewHandler(DocumentPreviewHandler documents) : IPreviewHandler
{
    // Large CJK font collections are about 20 MB.
    private const int MaxBytes = 32 * 1024 * 1024;

    public bool CanHandle(PreviewContext context) => context.Size is > 0 and <= MaxBytes &&
        context.Extension.ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc" or ".woff" or ".woff2";

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        var font = await Task.Run(() => ReadAsync(context.Path, cancellationToken), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return await WebPreview.CreateAsync(documents.Staging, context, Html,
            context.Extension.TrimStart('.').ToUpperInvariant(), "\uE8D2", null, cancellationToken, font);
    }

    private static async Task<byte[]> ReadAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        // The file can grow while it is read. Allocate only the checked length.
        var length = stream.Length;
        if (length > MaxBytes)
        {
            throw new InvalidDataException("The font is too large.");
        }

        var bytes = new byte[(int)length];
        await stream.ReadExactlyAsync(bytes, token);
        return bytes;
    }

    private static readonly string Html = DocumentPreviewHandler.Surface + $$"""
        <style>
        body { margin:24px 32px; font:12px "Segoe UI Variable Text","Segoe UI",sans-serif; color:light-dark(#1b1b1b,#ffffff) }
        p { font-family:{{WebPreview.FontFamily}}; line-height:1.35; margin:0; white-space:nowrap }
        header { padding-bottom:20px; margin-bottom:16px; border-bottom:1px solid light-dark(#0000000f,#ffffff15) }
        header p { font-size:28px }
        div { display:flex; gap:20px; align-items:baseline; margin:10px 0 }
        span { flex:none; width:20px; text-align:right; color:light-dark(#5d5d5d,#c5c5c5) }
        </style>
        <header><p>abcdefghijklmnopqrstuvwxyz<p>ABCDEFGHIJKLMNOPQRSTUVWXYZ<p>1234567890.:,;'"(!?)+-*/=</header>
        """ + string.Concat(new[] { 12, 18, 24, 36, 48, 60, 72 }.Select(size =>
            $"<div><span>{size}</span><p style='font-size:{size}px'>The quick brown fox jumps over the lazy dog. 1234567890</p></div>"));
}
