using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
        var (font, html) = await Task.Run(async () =>
        {
            var bytes = await ReadAsync(context.Path, cancellationToken);
            return (bytes, Format(FontCharacters.FindSample(bytes, LineLength * 3)));
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var preview = new WebPreview.Document(context, html, context.Extension.TrimStart('.').ToUpperInvariant(), "\uE8D2", Font: font);
        return await WebPreview.CreateAsync(documents.WebHost, preview, cancellationToken);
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
        CheckUnpackedSize(bytes);
        return bytes;
    }

    // A small WOFF or WOFF2 file can hold a very large font. DirectWrite rejects a file that needs more than its
    // header says, so check the header before anything unpacks the font.
    internal static void CheckUnpackedSize(ReadOnlySpan<byte> font)
    {
        if (font.Length >= 20 && (font.StartsWith("wOFF"u8) || font.StartsWith("wOF2"u8)) &&
            BinaryPrimitives.ReadUInt32BigEndian(font[16..]) > MaxBytes)
        {
            throw new InvalidDataException("The font is too large.");
        }
    }

    // Font icons are as wide as they are high, so fewer of them fit in a line than letters.
    private const int LineLength = 26;
    private const int IconCount = 12;

    internal static string Format(IReadOnlyList<Rune>? characters)
    {
        string[] lines = characters is null
            ? ["abcdefghijklmnopqrstuvwxyz", "ABCDEFGHIJKLMNOPQRSTUVWXYZ", "1234567890.:,;'\"(!?)+-*/="]
            : [.. characters.Chunk(LineLength).Select(Encode)];
        var sample = characters is null
            ? "The quick brown fox jumps over the lazy dog. 1234567890"
            : Encode(characters.Take(IconCount));
        return Style + $"<header>{string.Concat(lines.Select(line => $"<p>{line}"))}</header>" +
            string.Concat(new[] { 12, 18, 24, 36, 48, 60, 72 }.Select(size =>
                $"<div><span>{size}</span><p style='font-size:{size}px'>{sample}</p></div>"));
    }

    private static string Encode(IEnumerable<Rune> characters) =>
        string.Concat(characters.Select(character => $"&#{character.Value};"));

    private static readonly string Style = DocumentPreviewHandler.Surface + $$"""
        <style>
        body { margin:24px 32px; font:12px "Segoe UI Variable Text","Segoe UI",sans-serif; color:light-dark(#1b1b1b,#ffffff) }
        p { font-family:{{WebPreview.FontFamily}}; line-height:1.35; margin:0; white-space:nowrap }
        header { padding-bottom:20px; margin-bottom:16px; border-bottom:1px solid light-dark(#0000000f,#ffffff15) }
        header p { font-size:28px }
        div { display:flex; gap:20px; align-items:baseline; margin:10px 0 }
        span { flex:none; width:20px; text-align:right; color:light-dark(#5d5d5d,#c5c5c5) }
        </style>
        """;
}
