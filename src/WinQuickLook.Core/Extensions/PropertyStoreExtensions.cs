using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace WinQuickLook.Extensions;

internal static class PropertyStoreExtensions
{
    public static string? GetString(this IPropertyStore propertyStore, PROPERTYKEY key)
    {
        var hr = propertyStore.GetValue(key, out var value);

        try
        {
            return hr.Succeeded ? value.GetString() : null;
        }
        finally
        {
            PInvoke.PropVariantClear(ref value);
        }
    }

    public static string[] GetStringArray(this IPropertyStore propertyStore, PROPERTYKEY key)
    {
        var hr = propertyStore.GetValue(key, out var value);

        try
        {
            return hr.Succeeded ? value.GetStringArray() : [];
        }
        finally
        {
            PInvoke.PropVariantClear(ref value);
        }
    }
}
