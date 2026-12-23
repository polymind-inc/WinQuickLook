using System;
using System.IO;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;

using WinQuickLook.Preview;
using WinQuickLook.Services;
using WinQuickLook.Shell;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal sealed class PreviewWindow(WindowService preview) : Component
{
    public override Element Render()
    {
        var (theme, setTheme) = UseState(ElementTheme.Default);
        var state = UseObservable(preview.Previews);
        var session = state.Session;
        var current = session?.Context;
        var path = current?.Path ?? state.SelectedPath;
        var switching = state.IsLoading && current is not null;
        var (failedLaunch, setFailedLaunch) = UseState<PreviewContext?>(null);
        var error = state.Failed ? Strings.Get("ReadError")
            : current is not null && ReferenceEquals(current, failedLaunch) ? Strings.Get("LaunchError") : null;

        async void Open(bool chooseApp)
        {
            if (current is null || session != state.Session || state.IsLoading)
            {
                return;
            }

            try
            {
                var opened = await AssociationService.OpenAsync(current, chooseApp);

                if (state.Session != session || state.IsLoading)
                {
                    return;
                }

                if (opened)
                {
                    preview.Hide();
                }
                else if (!chooseApp)
                {
                    setFailedLaunch(current);
                }
            }
            catch (Exception)
            {
                if (state.Session == session && !state.IsLoading)
                {
                    setFailedLaunch(current);
                }
            }
        }

        var name = Path.GetFileName(path) ?? "WinQuickLook";
        var title = TitleBar(string.Empty).Tall().Content(
            TextBlock(name).FontSize(13).MaxLines(1)
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .HorizontalAlignment(HorizontalAlignment.Left)
                .Margin(right: 12)
                .ToolTip(path ?? name)
                .AutomationName(name)
                .HeadingLevel(AutomationHeadingLevel.Level1)
                .LiveRegion(AutomationLiveSetting.Polite));

        var themeName = Strings.Get(theme.ToString());
        var themeButton = DropDownButton(
            Icon(FontIcon(theme switch { ElementTheme.Dark => "\uE708", ElementTheme.Light => "\uE706", _ => "\uE790" }, fontSize: 16)),
            MenuItems(
                MenuItem(Strings.Get("Default"), () => setTheme(ElementTheme.Default)),
                MenuItem(Strings.Get("Light"), () => setTheme(ElementTheme.Light)),
                MenuItem(Strings.Get("Dark"), () => setTheme(ElementTheme.Dark))))
            .AccessKey("T").AutomationName(Strings.Format("Theme", themeName)).ToolTip(Strings.Format("Theme", themeName));

        title = title.PreferredTheme(theme switch
        {
            ElementTheme.Dark => WindowTitleBarTheme.Dark,
            ElementTheme.Light => WindowTitleBarTheme.Light,
            _ => WindowTitleBarTheme.UseDefaultAppMode
        });
        title = title.RightHeader(current is null ? themeButton : HStack(6, OpenWithButton(current, Open).IsEnabled(!switching), themeButton));

        return FlexColumn(
            title.Flex(shrink: 0),
            PreviewHost.Render(path, session, error).Flex(grow: 1, basis: 0),
            PreviewCommandBar.Render(session, switching).Flex(shrink: 0)
        ).RequestedTheme(theme).Backdrop(BackdropKind.Mica);
    }

    private static Element OpenWithButton(PreviewContext item, Action<bool> open)
    {
        if (item.IsDirectory)
        {
            return Button(Strings.Get("Folder"), () => open(false)).AccessKey("O");
        }

        var label = item.DefaultApp is null ? Strings.Get("Open") : Strings.Format("OpenIn", item.DefaultApp);

        return SplitButton(
            TextBlock(label).MaxWidth(160).TextTrimming(TextTrimming.CharacterEllipsis),
            () => open(false),
            MenuItems(
                MenuItem(label, () => open(false)),
                MenuItem(Strings.Get("Choose"), () => open(true))
            )
        ).AutomationName(label).AccessKey("O").ToolTip(label);
    }
}
