using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;

using Microsoft.UI.Xaml;
using Microsoft.Win32;

namespace WinQuickLook.Services;

// The registry works with and without package identity. Windows keeps a packaged app's values
// private and removes them when the app is uninstalled.
internal sealed class ThemeSetting(string key = @"Software\WinQuickLook") : INotifyPropertyChanged
{
    private const string ValueName = "Theme";

    public event PropertyChangedEventHandler? PropertyChanged;

    public ElementTheme Value { get; private set; } = Read(key);

    public void Set(ElementTheme value)
    {
        if (value == Value)
        {
            return;
        }

        Value = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
        try
        {
            using var settings = Registry.CurrentUser.CreateSubKey(key);
            settings.SetValue(ValueName, value.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            // The choice still applies until the app exits.
            Debug.WriteLine(ex);
        }
    }

    private static ElementTheme Read(string key)
    {
        try
        {
            using var settings = Registry.CurrentUser.OpenSubKey(key);
            return settings?.GetValue(ValueName) switch
            {
                nameof(ElementTheme.Light) => ElementTheme.Light,
                nameof(ElementTheme.Dark) => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            Debug.WriteLine(ex);
            return ElementTheme.Default;
        }
    }
}
