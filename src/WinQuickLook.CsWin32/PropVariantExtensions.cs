using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;

namespace Windows.Win32;

public static class PropVariantExtensions
{
    public static string? GetString(this in PROPVARIANT value)
    {
        ref readonly var variant = ref value.Anonymous.Anonymous;

        return variant.vt == VARENUM.VT_LPWSTR ? variant.Anonymous.pwszVal.ToString() : null;
    }

    public static unsafe string[] GetStringArray(this in PROPVARIANT value)
    {
        ref readonly var variant = ref value.Anonymous.Anonymous;

        if (variant.vt != (VARENUM.VT_VECTOR | VARENUM.VT_LPWSTR))
        {
            return [];
        }

        var vector = variant.Anonymous.calpwstr;
        var strings = new string[vector.cElems];

        for (var i = 0; i < strings.Length; i++)
        {
            strings[i] = vector.pElems[i].ToString() ?? string.Empty;
        }

        return strings;
    }
}
