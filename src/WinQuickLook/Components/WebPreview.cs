using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

using WinQuickLook.Preview;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal static class WebPreview
{
    private static string Header(HtmlAssets? assets)
    {
        var origin = assets?.BaseUri.GetLeftPart(UriPartial.Authority);
        var baseTag = assets is null ? "" : $"<base href=\"{assets.BaseUri}\">";
        return $"""
            <!doctype html><meta charset="utf-8">
            <meta http-equiv="x-dns-prefetch-control" content="off">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline' {origin}; img-src data: {origin}; base-uri {origin ?? "'none'"}; form-action 'none'">
            {baseTag}
            """;
    }

    private static void EnableAssets(CoreWebView2 core, HtmlAssets assets)
    {
        var environment = core.Environment;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                // Deny by default, including requests that fail while the view is closing.
                args.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
                if (args.Request.Method != "GET" || args.ResourceContext is not
                    (CoreWebView2WebResourceContext.Image or CoreWebView2WebResourceContext.Stylesheet))
                {
                    return;
                }

                var url = args.Request.Uri;
                var stylesheet = args.ResourceContext == CoreWebView2WebResourceContext.Stylesheet;
                if (await Task.Run(() => assets.Read(url, stylesheet)) is { } asset)
                {
                    args.Response = environment.CreateWebResourceResponse(
                        new MemoryStream(asset.Bytes).AsRandomAccessStream(), 200, "OK",
                        $"Content-Type: {asset.Mime}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
            finally
            {
                deferral.Complete();
            }
        };
    }

    public static async Task<PreviewSession> CreateAsync(Grid staging, PreviewContext context, string html, string detail, string glyph,
        PreviewSize? size, CancellationToken token)
    {
        if (Encoding.UTF8.GetByteCount(html) >= 2_000_000)
        {
            throw new InvalidDataException("Document exceeds the WebView2 string limit.");
        }

        var view = new WebView2 { IsTabStop = false };
        var page = context.Extension.ToLowerInvariant() is ".html" or ".htm" or ".xhtml";
        if (!page)
        {
            // Generated documents share the window surface. HTML files keep the browser's page color.
            view.DefaultBackgroundColor = Colors.Transparent;
        }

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
            HtmlAssets? assets = null;
            if (page && Path.GetDirectoryName(context.Path) is { } directory)
            {
                assets = new HtmlAssets(directory);
                EnableAssets(core, assets);
            }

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
                core.NavigateToString(Header(assets) + html);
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
            { Glyph = glyph, Detail = detail, PreferredSize = size };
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
