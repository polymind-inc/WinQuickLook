using System;
using System.Buffers;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using WinQuickLook.Components;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Preview.Handlers;

internal sealed class TextPreviewHandler : IPreviewHandler
{
    internal const int MaxBytes = 256 * 1024;

    private static readonly Encoding s_strictUtf8 = new UTF8Encoding(false, true);

    // Check UTF-32 before UTF-16 because both little-endian BOMs start with FF FE.
    private static readonly Encoding[] s_encodings =
        [Encoding.UTF8, Encoding.UTF32, new UTF32Encoding(true, true), Encoding.Unicode, Encoding.BigEndianUnicode];

    public bool CanHandle(PreviewContext context) => !context.IsDirectory &&
        (context.Extension.ToLowerInvariant() is "" or ".txt" or ".log" or ".csv" or ".tsv" or ".ini" or ".cfg" or
            ".conf" or ".yml" or ".yaml" || DocumentPreviewHandler.Supports(context.Extension));

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        var (text, encoding, truncated) = await Task.Run(() => ReadAsync(context.Path, cancellationToken), cancellationToken);
        var detail = truncated ? $"{encoding}   ·   {Strings.Get("Truncated")}" : encoding;

        return new PreviewSession(context, () => text.Length == 0
            ? PreviewHost.Center(TextBlock(Strings.Get("EmptyText")))
            : ScrollViewer(TextBlock(text)
                .FontFamily("Consolas")
                .FontSize(15)
                .LineHeight(23)
                .TextWrapping(TextWrapping.Wrap)
                .IsTextSelectionEnabled()
                .Margin(22, 18))
                .HorizontalScrollMode(ScrollMode.Disabled)
                .Set(viewer => viewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch))
        {
            Glyph = "\uE8A5",
            Detail = detail
        };
    }

    internal static async Task<(string Text, string EncodingName, bool Truncated)> ReadAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var length = stream.Length;
        var count = (int)Math.Min(length, MaxBytes);
        var buffer = ArrayPool<byte>.Shared.Rent(count);

        try
        {
            var read = await stream.ReadAtLeastAsync(buffer.AsMemory(0, count), count, throwOnEndOfStream: false, token);
            token.ThrowIfCancellationRequested();
            return DecodeText(buffer.AsSpan(0, read), read == MaxBytes && length > MaxBytes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    internal static (string Text, string EncodingName, bool Truncated) DecodeText(ReadOnlySpan<byte> bytes, bool truncated)
    {
        var encoding = DetectBom(bytes);
        var offset = encoding?.GetPreamble().Length ?? 0;
        encoding ??= s_strictUtf8;

        string text;

        try
        {
            text = Decode(bytes[offset..], encoding, truncated);
        }
        catch (DecoderFallbackException) when (offset == 0)
        {
            encoding = CodePagesEncodingProvider.Instance.GetEncoding(932, EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback)!;
            text = Decode(bytes, encoding, truncated);
        }

        foreach (var character in text)
        {
            if (char.IsControl(character) && !char.IsWhiteSpace(character))
            {
                throw new InvalidDataException("Binary data is not a text preview.");
            }
        }

        return (text, encoding.WebName.ToUpperInvariant(), truncated);
    }

    private static Encoding? DetectBom(ReadOnlySpan<byte> bytes)
    {
        foreach (var encoding in s_encodings)
        {
            if (bytes.StartsWith(encoding.Preamble))
            {
                return encoding;
            }
        }

        return null;
    }

    private static string Decode(ReadOnlySpan<byte> bytes, Encoding encoding, bool truncated)
    {
        if (!truncated)
        {
            return encoding.GetString(bytes);
        }

        // Decode directly into the string, ignoring any incomplete trailing character.
        var decoder = encoding.GetDecoder();
        var length = decoder.GetCharCount(bytes, flush: false);
        return string.Create(length, bytes, (chars, input) => decoder.GetChars(input, chars, flush: false));
    }
}
