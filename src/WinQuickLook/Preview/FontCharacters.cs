using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

using Windows.Win32;
using Windows.Win32.Graphics.DirectWrite;

namespace WinQuickLook.Preview;

internal static class FontCharacters
{
    // Without the Latin alphabet, WebView2 draws the usual sample in another font.
    // Returns the characters of the font to show instead, or null if the usual sample works.
    internal static IReadOnlyList<Rune>? FindSample(byte[] font, int count)
    {
        try
        {
            return SelectSample(ReadRanges(font), count);
        }
        catch (Exception ex)
        {
            // WebView2 may still accept the font.
            Debug.WriteLine(ex);
            return null;
        }
    }

    internal static IReadOnlyList<Rune>? SelectSample(IReadOnlyList<(uint First, uint Last)> ranges, int count)
    {
        if (Contains('A', 'Z') && Contains('a', 'z'))
        {
            return null;
        }

        // Letters and icons tell more about a font than the punctuation that comes before them.
        var runes = ranges.SelectMany(range => Expand(range.First, range.Last)).Where(IsVisible)
            .OrderByDescending(rune => Rune.IsLetter(rune) || Rune.GetUnicodeCategory(rune) == UnicodeCategory.PrivateUse)
            .Take(count).ToArray();
        return runes.Length > 0 ? runes : null;

        bool Contains(uint first, uint last) => ranges.Any(range => range.First <= first && range.Last >= last);

        // DirectWrite lists the characters of a symbol font twice, as U+0020 to U+00FF and as U+F020 to U+F0FF.
        bool IsVisible(Rune rune) =>
            !(rune.Value is >= 0xF020 and <= 0xF0FF && Contains((uint)rune.Value - 0xF000, (uint)rune.Value - 0xF000)) &&
            Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format or
                UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or
                UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or
                UnicodeCategory.OtherNotAssigned);
    }

    private static IEnumerable<Rune> Expand(uint first, uint last)
    {
        for (var value = first; value <= Math.Min(last, 0x10FFFF); value++)
        {
            if (Rune.TryCreate(value, out var rune))
            {
                yield return rune;
            }
        }
    }

    // Reads the first font of a collection, which is also the one that WebView2 shows.
    private static unsafe (uint First, uint Last)[] ReadRanges(byte[] font)
    {
        PInvoke.DWriteCreateFactory<IDWriteFactory5>(DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_ISOLATED, out var factory).ThrowOnFailure();
        ReadOnlySpan<byte> data = font;
        var container = factory.AnalyzeContainerType(font);
        if (container is DWRITE_CONTAINER_TYPE.DWRITE_CONTAINER_TYPE_WOFF or DWRITE_CONTAINER_TYPE.DWRITE_CONTAINER_TYPE_WOFF2)
        {
            factory.UnpackFontFile(container, font, out var stream).ThrowOnFailure();
            stream.GetFileSize(out var size).ThrowOnFailure();
            stream.ReadFileFragment(out var start, 0, size, out var fragment).ThrowOnFailure();
            data = new ReadOnlySpan<byte>(start, checked((int)size)).ToArray();
            stream.ReleaseFileFragment(fragment);
        }

        factory.CreateInMemoryFontFileLoader(out var loader).ThrowOnFailure();
        factory.RegisterFontFileLoader(loader).ThrowOnFailure();
        try
        {
            loader.CreateInMemoryFontFileReference(factory, data, null!, out var file).ThrowOnFailure();
            file.Analyze(out var supported, out _, out var type, out _).ThrowOnFailure();
            if (!supported)
            {
                return [];
            }

            factory.CreateFontFace(type, [file], 0, DWRITE_FONT_SIMULATIONS.DWRITE_FONT_SIMULATIONS_NONE, out var created).ThrowOnFailure();
            var face = (IDWriteFontFace1)created;
            // The first call only reports how many ranges there are.
            face.GetUnicodeRanges(default, out var length);
            var ranges = new DWRITE_UNICODE_RANGE[length];
            face.GetUnicodeRanges(ranges, out _).ThrowOnFailure();
            return [.. ranges.Select(range => (range.first, range.last))];
        }
        finally
        {
            factory.UnregisterFontFileLoader(loader);
        }
    }
}
