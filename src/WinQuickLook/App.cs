using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

using Microsoft.UI.Reactor;

using WinQuickLook.Components;
using WinQuickLook.Services;

namespace WinQuickLook;

internal sealed class App : IDisposable
{
    private KeyboardHookService? _keyboard;

    public void Start()
    {
        ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;

        var preview = new WindowService();
        _keyboard = new KeyboardHookService(preview);
        var icon = WindowIcon.FromPath(Path.Combine(AppContext.BaseDirectory, "Icon.ico"));
        var tray = ReactorApp.OpenTrayIcon(new TrayIconSpec(icon, "WinQuickLook"));

        tray.Click += (_, _) => preview.Toggle();
        TrayMenu? menu = null;
        tray.RightClick += async (_, _) =>
        {
            menu ??= new TrayMenu(preview.Theme, preview.Toggle, () => ExitAsync(preview));
            await menu.ShowAsync(preview.IsVisible);
        };
    }

    private Task ExitAsync(WindowService preview) =>
        ExitAsync(_keyboard?.StopAsync() ?? Task.CompletedTask, preview.ShutdownAsync, () => ReactorApp.Exit(), TimeSpan.FromSeconds(2));

    internal static async Task ExitAsync(Task keyboardStopped, Func<ValueTask> close, Action exit, TimeSpan timeout)
    {
        try
        {
            // A stalled hook or Shell handler must not delay the other cleanup or extend the deadline.
            await Task.WhenAll(keyboardStopped, close().AsTask()).WaitAsync(timeout);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        finally
        {
            exit();
        }
    }

    public void Dispose()
    {
        _ = _keyboard?.StopAsync();
        _keyboard = null;
    }
}
