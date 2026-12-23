using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

using WinQuickLook.Preview;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal static class WebPreview
{
    private const string Header = """
        <!doctype html><meta charset="utf-8">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; form-action 'none'">
        """;

    public static async Task<PreviewSession> CreateAsync(Grid staging, PreviewContext context, string html, string detail, CancellationToken token)
    {
        if (Encoding.UTF8.GetByteCount(html) >= 2_000_000)
        {
            throw new InvalidDataException("Document exceeds the WebView2 string limit.");
        }

        var view = new WebView2 { IsTabStop = false };
        staging.Children.Add(view);

        try
        {
            await view.EnsureCoreWebView2Async().AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
            token.ThrowIfCancellationRequested();

            var core = view.CoreWebView2;
            core.Settings.IsScriptEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            var initial = true;
            core.NavigationStarting += (_, args) =>
            {
                args.Cancel = !initial || !(args.Uri == "about:blank" || args.Uri.StartsWith("data:text/html", StringComparison.Ordinal));
                initial = false;
            };

            void OnLoaded(object sender, RoutedEventArgs args) => ApplyTheme(view, args);

            void ApplyTheme(FrameworkElement sender, object args)
            {
                core.Profile.PreferredColorScheme = sender.ActualTheme == ElementTheme.Dark
                    ? CoreWebView2PreferredColorScheme.Dark
                    : CoreWebView2PreferredColorScheme.Light;
            }

            AutomationProperties.SetName(view, context.Name);
            view.ActualThemeChanged += ApplyTheme;
            view.Loaded += OnLoaded;

            // Keep the current preview visible until navigation has replaced the blank page.
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args) =>
                ready.TrySetResult(args.IsSuccess);

            core.NavigationCompleted += OnNavigationCompleted;
            try
            {
                core.NavigateToString(Header + html);
                if (!await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), token))
                {
                    throw new InvalidDataException("Unable to load the preview document.");
                }
            }
            finally
            {
                core.NavigationCompleted -= OnNavigationCompleted;
            }

            view.IsTabStop = true;
            return new PreviewSession(context, () => XamlHost(() => view), () =>
            {
                view.Loaded -= OnLoaded;
                view.ActualThemeChanged -= ApplyTheme;
                view.Close();
                return ValueTask.CompletedTask;
            })
            { Glyph = "\uE774", Detail = detail };
        }
        catch
        {
            view.Close();
            throw;
        }
        finally
        {
            staging.Children.Remove(view);
        }
    }
}
