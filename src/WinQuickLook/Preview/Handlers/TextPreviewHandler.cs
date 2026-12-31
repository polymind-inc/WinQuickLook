using System;
using System.Buffers;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using Windows.Win32.Foundation;
using Windows.Win32.Globalization;

using WinQuickLook.Components;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Preview.Handlers;

internal sealed class TextPreviewHandler(bool fallback = false) : IPreviewHandler
{
    internal const int MaxBytes = 256 * 1024;

    private static readonly Encoding s_strictUtf8 = new UTF8Encoding(false, true);

    // Check UTF-32 before UTF-16 because both little-endian BOMs start with FF FE.
    private static readonly Encoding[] s_encodings =
        [Encoding.UTF8, Encoding.UTF32, new UTF32Encoding(true, true), Encoding.Unicode, Encoding.BigEndianUnicode];

    public bool CanHandle(PreviewContext context) => fallback
        ? context.CanProbe && !IsKnownText(context)
        : !context.IsDirectory && IsKnownText(context);

    private static bool IsKnownText(PreviewContext context) =>
        (context.Extension.ToLowerInvariant() is "" or ".txt" or ".log" or ".csv" or ".tsv" or ".ini" or ".cfg" or
            ".conf" or ".yml" or ".yaml" or ".gitignore" or ".gitattributes" or ".sh" or ".bat" or ".cmd" or
            ".patch" or ".diff" or ".boo" or ".atg" or ".tex" || DocumentPreviewHandler.Supports(context.Extension));

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        var (source, table) = await Task.Run(async () =>
        {
            var input = await ReadAsync(context.Path, cancellationToken);
            var parsed = context.Extension.ToLowerInvariant() switch
            {
                ".csv" => DelimitedTable.Parse(input.Text, ',', input.Truncated, cancellationToken),
                ".tsv" => DelimitedTable.Parse(input.Text, '\t', input.Truncated, cancellationToken),
                _ => null
            };
            return (input, parsed);
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var detail = source.EncodingName;
        if (table?.Truncated ?? source.Truncated)
        {
            detail += $" · {Strings.Get("Truncated")}";
        }

        if (table is null)
        {
            return CreateText(context, source.Text, detail);
        }

        return TablePreview.Create(context, table, $"{context.Extension[1..].ToUpperInvariant()} · {detail}");
    }

    private static PreviewSession CreateText(PreviewContext context, string text, string detail)
    {
        return new PreviewSession(context, () => text.Length == 0
            ? PreviewHost.Center(TextBlock(Strings.Get("EmptyText")))
            : ScrollViewer(TextBlock(text)
                .FontFamily("Consolas")
                .FontSize(14)
                .LineHeight(22)
                .TextWrapping(TextWrapping.Wrap)
                .IsTextSelectionEnabled()
                .Margin(24, 16))
                .HorizontalScrollMode(ScrollMode.Disabled)
                .Set(viewer => viewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch))
        {
            PreferredSize = text.Length == 0 ? PreviewSize.Summary : FitText(text, wrap: true),
            Glyph = "\uE8A5",
            Detail = detail
        };
    }

    // Short files do not need the full window. Longer files keep the normal size.
    internal static PreviewSize? FitText(string text, bool wrap)
    {
        const int columns = 88;
        const int maxRows = 32;
        var rows = 0;
        var widest = columns;
        // Blank lines at the end are shown as well, and code has line numbers for them.
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            var (lineRows, cells) = Measure(line, wrap ? columns : int.MaxValue);
            rows += lineRows;
            if (rows > maxRows)
            {
                return null;
            }

            widest = wrap ? columns : Math.Max(widest, cells);
        }

        return new PreviewSize(widest * 8 + 96, Math.Max(PreviewSize.Summary.Height, rows * 22 + 112),
            wrap ? PreviewSizeKind.Text : PreviewSizeKind.Window);
    }

    // Words move to the next row as a whole. Wide characters can wrap anywhere.
    private static (int Rows, int Cells) Measure(ReadOnlySpan<char> line, int columns)
    {
        var rows = 1;
        var used = 0;
        var word = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            var wide = IsWide(rune.Value);
            if (!wide && !Rune.IsWhiteSpace(rune))
            {
                word++;
                continue;
            }

            Place(word);
            word = 0;
            if (wide)
            {
                Place(2);
            }
            else
            {
                // A tab ends at the next multiple of four columns.
                used += rune.Value == '\t' ? 4 - used % 4 : 1;
            }
        }

        Place(word);
        return (rows, used);

        void Place(int cells)
        {
            if (cells == 0)
            {
                return;
            }

            if (used > 0 && used + cells > columns)
            {
                rows++;
                used = 0;
            }

            used += cells;
            if (used > columns)
            {
                rows += (used - 1) / columns;
                used = (used - 1) % columns + 1;
            }
        }
    }

    // CJK characters and emoji take two columns in the fallback fonts.
    private static bool IsWide(int value) => value is
        >= 0x1100 and <= 0x115f or >= 0x2e80 and <= 0x303e or >= 0x3041 and <= 0x4dbf or >= 0x4e00 and <= 0xa4cf or
        >= 0xa960 and <= 0xa97f or >= 0xac00 and <= 0xd7a3 or >= 0xf900 and <= 0xfaff or >= 0xfe30 and <= 0xfe6f or
        >= 0xff00 and <= 0xff60 or >= 0xffe0 and <= 0xffe6 or >= 0x1f300 and <= 0x1faff or >= 0x20000 and <= 0x3fffd;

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
        // ASCII in BOM-less UTF-16 also decodes as UTF-8 with embedded NULs.
        encoding ??= DetectUtf16(bytes) ?? s_strictUtf8;

        string text;

        try
        {
            text = Decode(bytes[offset..], encoding, truncated);
        }
        catch (DecoderFallbackException) when (ReferenceEquals(encoding, s_strictUtf8))
        {
            encoding = GetDetectedEncoding(DetectCodePage(bytes));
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

    private static Encoding? DetectUtf16(ReadOnlySpan<byte> bytes)
    {
        var pairs = Math.Min(bytes.Length / 2, 512);
        if (pairs < 4 || !bytes[..(pairs * 2)].Contains((byte)0))
        {
            return null;
        }

        var even = 0;
        var odd = 0;
        for (var i = 0; i < pairs * 2; i += 2)
        {
            even += bytes[i] == 0 ? 1 : 0;
            odd += bytes[i + 1] == 0 ? 1 : 0;
        }

        // Require a strong one-sided pattern so isolated NULs still fail the binary check.
        if (odd * 2 >= pairs && even * 8 < pairs)
        {
            return GetDetectedEncoding(1200);
        }

        return even * 2 >= pairs && odd * 8 < pairs ? GetDetectedEncoding(1201) : null;
    }

    internal static Encoding GetDetectedEncoding(int codePage)
    {
        var encoder = EncoderFallback.ExceptionFallback;
        var decoder = DecoderFallback.ExceptionFallback;
        return CodePagesEncodingProvider.Instance.GetEncoding(codePage, encoder, decoder)
            ?? Encoding.GetEncoding(codePage, encoder, decoder);
    }

    private static unsafe int DetectCodePage(ReadOnlySpan<byte> bytes)
    {
        var detector = CMultiLanguage.CreateInstance<IMultiLanguage2>();
        var length = bytes.Length;
        var count = 1;
        DetectEncodingInfo info;
        fixed (byte* input = bytes)
        {
            if (detector.DetectInputCodepage(0, 0, new PSTR(input), ref length, &info, ref count).Succeeded &&
                count > 0 && info.nCodePage != 0)
            {
                return (int)info.nCodePage;
            }
        }

        return 1252;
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
