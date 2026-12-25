using System;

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
        var theme = UseObservable(preview.Theme).Value;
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
        // WinUI treats the entire LeftHeader as interactive. Content lets us reserve
        // pointer input for the button while keeping the file information draggable.
        var titleContent = Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Star()],
            Border(TextBlock(session?.Glyph ?? "\uE7C3").FontFamily("Segoe Fluent Icons").FontSize(18)
                .HorizontalAlignment(HorizontalAlignment.Center).VerticalAlignment(VerticalAlignment.Center)
                .Foreground(Theme.Ref("AccentTextFillColorPrimaryBrush")))
                .Size(32, 32).CornerRadius(8)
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
                .Margin(10, 0, 12, 0).VerticalAlignment(VerticalAlignment.Center).Grid(column: 1),
            current is null ? Empty() : OpenWithButton(current, Open, compact)
                .IsEnabled(!switching).IsDragRegion(false).VerticalAlignment(VerticalAlignment.Center).Grid(column: 2))
            .IsDragRegion(true).Margin(right: 8);

        var fullScreen = Button(Icon(FontIcon("\uE740", fontSize: 16)), preview.ToggleFullScreen)
            .SubtleButton().Size(48, 48).Padding(0).CornerRadius(0).AutomationId("FullScreen")
            .AccessKey("F").AutomationName(Strings.Get("FullScreen")).ToolTip(PreviewShortcuts.ToolTip("FullScreen"));
        var title = TitleBar(string.Empty).NoIcon().Tall().Content(titleContent).RightHeader(fullScreen)
            .AutoRefreshDragRegions()
            .Set(bar =>
            {
                bar.Resources["TitleBarContentHorizontalAlignment"] = HorizontalAlignment.Stretch;
                // The file information provides drag space, so place full screen next to Close.
                bar.Resources["TitleBarMinDragRegionWidth"] = 0d;
            })
            .PreferredTheme(theme switch
            {
                ElementTheme.Dark => WindowTitleBarTheme.Dark,
                ElementTheme.Light => WindowTitleBarTheme.Light,
                _ => WindowTitleBarTheme.UseDefaultAppMode
            });

        var content = PreviewHost.Render(path, session, error).Flex(grow: 1, basis: 0);
        var header = title.Flex(shrink: 0);
        var layout = current is not null && ReferenceEquals(current, failedLaunch)
            ? FlexColumn(header, content, InfoBar(Strings.Get("Error"), Strings.Get("LaunchError")).Error().IsClosable(true).Flex(shrink: 0))
            : FlexColumn(header, content);
        return Grid([GridSize.Star()], [GridSize.Star()],
            XamlHost(() => preview.Documents.Staging).Width(1).Height(1), layout)
            .RequestedTheme(theme).Backdrop(BackdropKind.Mica);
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
