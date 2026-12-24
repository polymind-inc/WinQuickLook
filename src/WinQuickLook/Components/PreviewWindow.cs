using System;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;

using WinQuickLook.Preview;
using WinQuickLook.Services;
using WinQuickLook.Shell;

using static Microsoft.UI.Reactor.Factories;

using Controls = Microsoft.UI.Xaml.Controls;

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
        var error = state.Failed ? Strings.Get("ReadError") : null;

        async void Open(bool chooseApp)
        {
            if (current is null || session != state.Session || state.IsLoading)
            {
                return;
            }

            try
            {
                setFailedLaunch(null);
                var opened = await AssociationService.OpenAsync(current, chooseApp, preview.Handle);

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

        var name = path is null ? "WinQuickLook" : PreviewContext.DisplayName(path);
        var (width, _) = UseWindowSize();
        var compact = width < 680;
        var details = Details(session);
        var identity = HStack(10,
            Border(TextBlock(session?.Glyph ?? "\uE7C3").FontFamily("Segoe Fluent Icons").FontSize(18)
                .HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center)
                .Foreground(Theme.Ref("AccentTextFillColorPrimaryBrush")))
                .Width(32).Height(32).CornerRadius(8)
                .Background(Theme.Ref("ControlFillColorDefaultBrush"))
                .VerticalAlignment(VerticalAlignment.Center),
            VStack(0,
                TextBlock(name).FontSize(14).SemiBold().MaxLines(1)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .ToolTip(path ?? name).AutomationName(name)
                    .HeadingLevel(AutomationHeadingLevel.Level1)
                    .LiveRegion(AutomationLiveSetting.Polite),
                TextBlock(details).FontSize(12).MaxLines(1)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .Foreground(Theme.Ref("TextFillColorSecondaryBrush"))
                    .ToolTip(current is null ? details : details + Environment.NewLine + Strings.Format("Modified", current.Modified)))
                .MaxWidth(Math.Max(64, width - (compact ? 358 : 490)))
                .VerticalAlignment(VerticalAlignment.Center))
            .Margin(left: 12);

        var more = MoreButton(theme, value => setTheme(value));
        var title = TitleBar(string.Empty).NoIcon().Tall().LeftHeader(identity).PreferredTheme(theme switch
        {
            ElementTheme.Dark => WindowTitleBarTheme.Dark,
            ElementTheme.Light => WindowTitleBarTheme.Light,
            _ => WindowTitleBarTheme.UseDefaultAppMode
        });
        title = title.RightHeader(current is null ? more : HStack(6, OpenWithButton(current, Open, compact).IsEnabled(!switching), more));

        var content = PreviewHost.Render(path, session, error).Flex(grow: 1, basis: 0);
        var header = title.Flex(shrink: 0);
        var layout = current is not null && ReferenceEquals(current, failedLaunch)
            ? FlexColumn(header, content, InfoBar(Strings.Get("Error"), Strings.Get("LaunchError")).Error().IsClosable(true).Flex(shrink: 0))
            : FlexColumn(header, content);
        return Grid([GridSize.Star()], [GridSize.Star()],
            XamlHost(() => preview.Documents.Staging).Width(1).Height(1), layout)
            .RequestedTheme(theme).Backdrop(BackdropKind.Mica);
    }

    private Element MoreButton(ElementTheme theme, Action<ElementTheme> setTheme)
    {
        var menu = new Controls.MenuFlyout();
        var fullScreen = new Controls.MenuFlyoutItem
        {
            Text = Strings.Get("FullScreen"),
            Icon = new Controls.FontIcon { Glyph = "\uE740" },
            KeyboardAcceleratorTextOverride = "F11"
        };
        fullScreen.Click += (_, _) => preview.ToggleFullScreen();
        menu.Items.Add(fullScreen);
        var themes = new Controls.MenuFlyoutSubItem
        {
            Text = Strings.Format("Theme", Strings.Get(theme.ToString())),
            Icon = new Controls.FontIcon { Glyph = "\uE790" }
        };
        foreach (var value in new[] { ElementTheme.Default, ElementTheme.Light, ElementTheme.Dark })
        {
            var option = new Controls.RadioMenuFlyoutItem
            {
                Text = Strings.Get(value.ToString()),
                IsChecked = value == theme
            };
            option.Click += (_, _) => setTheme(value);
            themes.Items.Add(option);
        }
        menu.Items.Add(themes);

        return Button(Icon(FontIcon("\uE712", fontSize: 16)), () => { })
            .SubtleButton().Width(34).Height(32).Padding(0)
            .AccessKey("T").AutomationName(Strings.Get("More")).ToolTip(Strings.Get("More"))
            .Set(button => button.Flyout = menu);
    }

    private static Element OpenWithButton(PreviewContext item, Action<bool> open, bool compact)
    {
        if (item.IsDirectory)
        {
            return Button(Strings.Get(compact ? "Open" : "Folder"), () => open(false)).AccessKey("O");
        }

        var label = item.DefaultApp is null ? Strings.Get("Open") : Strings.Format("OpenIn", item.DefaultApp);

        return SplitButton(
            TextBlock(compact ? Strings.Get("Open") : label).MaxWidth(152).TextTrimming(TextTrimming.CharacterEllipsis),
            () => open(false),
            MenuItems(
                MenuItem(label, () => open(false)),
                MenuItem(Strings.Get("Choose"), () => open(true))
            )
        ).AutomationName(label).AccessKey("O").ToolTip(label);
    }

    private static string Details(PreviewSession? session)
    {
        var item = session?.Context;
        var details = item switch
        {
            null => "",
            { Size: long size } => FormatSize(size),
            _ => Strings.Format("Created", item.Created)
        };

        if (session?.Detail is { } detail)
        {
            details = $"{detail}   ·   {details}";
        }

        return details;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes == 1 ? Strings.Get("Byte") : Strings.Format("Bytes", bytes);
        }

        string[] units = ["KB", "MB", "GB", "TB", "PB", "EB"];
        var value = (double)bytes;
        var unit = 0;

        while (value >= 1024)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.##} {units[unit - 1]}";
    }
}
