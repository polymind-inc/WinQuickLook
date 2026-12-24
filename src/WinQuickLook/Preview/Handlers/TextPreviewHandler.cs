using System;
using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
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
        var (text, encoding, truncated) = await Task.Run(() => ReadAsync(context.Path, cancellationToken), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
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
        var detector = (IMultiLanguage2)new CMultiLanguage();
        try
        {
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
        finally
        {
            Marshal.ReleaseComObject(detector);
        }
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
