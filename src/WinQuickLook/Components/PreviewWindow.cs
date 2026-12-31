using System;

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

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
        var pendingTitle = state.PendingTitle;
        var titleSession = pendingTitle ?? session;
        var current = titleSession?.Context;
        var path = current?.Path ?? state.SelectedPath;
        var switching = state.IsLoading && current is not null;
        var (failedLaunch, setFailedLaunch) = UseState<string?>(null);
        var error = state.Failed ? Strings.Get("ReadError") : null;

        // Reactor runs the previous effect's cleanup after committing the replacement.
        UseEffect(() => session is null ? static () => { } : session.Attach(), session?.VisualKey);
        UseEffect(() =>
        {
            if (pendingTitle is not null)
            {
                state.TitleCommitted(pendingTitle);
            }
        }, pendingTitle);

        async void Open(bool chooseApp)
        {
            if (session is null || !state.CanOpen(session))
            {
                return;
            }

            try
            {
                setFailedLaunch(null);
                var opened = await AssociationService.OpenAsync(session.Context, chooseApp, preview.Handle);

                if (!state.CanOpen(session))
                {
                    return;
                }

                if (opened)
                {
                    preview.Hide();
                }
                else if (!chooseApp)
                {
                    setFailedLaunch(session.RenderKey);
                }
            }
            catch (Exception)
            {
                if (state.CanOpen(session))
                {
                    setFailedLaunch(session.RenderKey);
                }
            }
        }

        var name = path is null ? "WinQuickLook" : PreviewContext.DisplayName(path);
        var compact = !UseBreakpoint(680);
        var details = Details(titleSession);
        var detailsTip = current is null ? details : details + Environment.NewLine + Strings.Format("Modified", current.Modified);
        // WinUI treats the entire LeftHeader as interactive. Content lets us reserve
        // pointer input for the button while keeping the file information draggable.
        var titleContent = Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Star()],
            Border(TextBlock(titleSession?.Glyph ?? "\uE7C3").FontFamily("Segoe Fluent Icons").FontSize(18)
                .Center().Foreground(Theme.AccentText))
                .Size(32, 32).CornerRadius(8)
                .Background(Theme.ControlFill)
                .VerticalAlignment(VerticalAlignment.Center),
            VStack(0,
                UseTitleText(name, path ?? name).FontSize(14).SemiBold().AutomationName(name)
                    .HeadingLevel(AutomationHeadingLevel.Level1)
                    .LiveRegion(AutomationLiveSetting.Polite),
                UseTitleText(details, detailsTip).FontSize(12)
                    .Foreground(Theme.SecondaryText))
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
        var layout = FlexColumn(header, content,
            When(session is not null && session.RenderKey == failedLaunch,
                () => InfoBar(Strings.Get("Error"), Strings.Get("LaunchError"))
                    .Error().Closed(() => setFailedLaunch(null)).Flex(shrink: 0)));
        // WebPreview temporarily adds its own children while loading. Keep this grid stable.
        var staging = Memo(_ => Grid([GridSize.Star()], [GridSize.Star()])
            .Size(1, 1).Opacity(0).IsHitTestVisible(false)
            .Set(grid => grid.AllowFocusOnInteraction = false)
            .Ref(preview.WebPreviews.Staging));
        return Grid([GridSize.Star()], [GridSize.Star()], staging, layout)
            .RequestedTheme(theme).Backdrop(BackdropKind.Mica);
    }

    private TextBlockElement UseTitleText(string text, string tip)
    {
        var tooltip = UseMemo(() => new ToolTip { Content = tip }, tip);
        return TextBlock(text).MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis)
            .HorizontalAlignment(HorizontalAlignment.Left)
            .Set(label => ToolTipService.SetToolTip(label, tooltip))
            // WinUI can keep a wide tooltip open as the pointer moves into the adjacent drag area.
            .OnPointerExited((_, _) => tooltip.IsOpen = false);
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
            // The summary of a folder already lists the created date.
            details = item is { IsDirectory: true } ? detail : $"{detail} · {details}";
        }

        return details;
    }

    internal static string FormatSize(long bytes)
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
