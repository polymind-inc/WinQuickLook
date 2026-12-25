using System;

using Microsoft.UI.Xaml;
using Microsoft.Win32;

using WinQuickLook.Services;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class ThemeSettingTests : IDisposable
{
    private readonly string _key = $@"Software\WinQuickLook.Tests\{Guid.NewGuid():N}";

    [Fact]
    public void RemembersTheThemeAndNotifiesOncePerChange()
    {
        var setting = new ThemeSetting(_key);
        Assert.Equal(ElementTheme.Default, setting.Value);

        var changes = 0;
        setting.PropertyChanged += (_, _) => changes++;
        setting.Set(ElementTheme.Dark);
        setting.Set(ElementTheme.Dark);
        Assert.Equal(1, changes);
        Assert.Equal(ElementTheme.Dark, new ThemeSetting(_key).Value);

        setting.Set(ElementTheme.Default);
        Assert.Equal(ElementTheme.Default, new ThemeSetting(_key).Value);
    }

    [Theory]
    [InlineData("Blue")]
    [InlineData("2")]
    [InlineData(2)]
    public void IgnoresUnknownValues(object value)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(_key))
        {
            key.SetValue("Theme", value);
        }

        Assert.Equal(ElementTheme.Default, new ThemeSetting(_key).Value);
    }

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);
}
