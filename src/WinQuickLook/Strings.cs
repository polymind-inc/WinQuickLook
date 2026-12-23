using Microsoft.Windows.ApplicationModel.Resources;

namespace WinQuickLook;

internal static class Strings
{
    private static readonly ResourceLoader s_resources = new();

    public static string Get(string key) => s_resources.GetString(key);

    public static string Format(string key, object argument) => string.Format(Get(key), argument);
}
