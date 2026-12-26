using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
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
    // The 800 px column of a Markdown document with its padding, and the tallest text that gets a smaller window.
    private const double MarkdownWidth = 864;
    private const double MarkdownHeight = 720;

    // WebView2 fills an unstyled page with the dark color even if its text stays black.
    // Canvas follows the color scheme of the page instead. The body normally supplies the background of the
    // whole page, but not if the root has an image. An image may be missing, so it needs a color as well.
    // The root then takes the color scheme of the body, which holds the text.
    // The page can have other colors in the other theme, so running this again starts from its own styles.
    private const string PageBackground = """
        {
            // An element ID in the page cannot take the place of a symbol.
            const reset = Symbol.for('reset');
            window[reset]?.();
            const root = document.documentElement, body = document.body ?? root;
            if ([root, body].every(e => /^rgba\(.*, 0\)$|\/ 0\)$/.test(getComputedStyle(e).backgroundColor))) {
                const target = getComputedStyle(root).backgroundImage === 'none' ? body : root;
                const styles = target.style.cssText;
                window[reset] = () => target.style.cssText = styles;
                target.style.setProperty('color-scheme', getComputedStyle(body).colorScheme, 'important');
                target.style.setProperty('background-color', 'Canvas', 'important');
            }
        }
        matchMedia('(prefers-color-scheme: dark)').matches;
        """;

    // Pages with a font name it by this family.
    internal const string FontFamily = "preview-font";

    internal static string Header(HtmlAssets? assets, Uri? font)
    {
        var origin = assets?.BaseUri.GetLeftPart(UriPartial.Authority);
        var baseTag = assets is null ? "" : $"<base href=\"{assets.BaseUri}\">";
        var fontRule = font is null ? "" : $"<style>@font-face {{ font-family:{FontFamily}; src:url({font}) }}</style>";
        return $"""
            <!doctype html><meta charset="utf-8">
            <meta http-equiv="x-dns-prefetch-control" content="off">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline' {origin}; img-src data: {origin}; font-src {font?.GetLeftPart(UriPartial.Authority) ?? "'none'"}; base-uri {origin ?? "'none'"}; form-action 'none'">
            {baseTag}{fontRule}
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

    // The font comes from memory. Every other request is denied.
    private static void EnableFont(CoreWebView2 core, Uri uri, byte[] font)
    {
        var environment = core.Environment;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, args) =>
        {
            // The document has an opaque origin, so the font needs a cross-origin header.
            args.Response = args.Request.Method == "GET" && args.Request.Uri == uri.AbsoluteUri &&
                args.ResourceContext == CoreWebView2WebResourceContext.Font
                ? environment.CreateWebResourceResponse(new MemoryStream(font, writable: false).AsRandomAccessStream(), 200, "OK",
                    "Content-Type: application/octet-stream\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-store")
                : environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
        };
    }

    // Scripts from the app still run while the scripts of the page are disabled.
    private static Task<string> RunAsync(CoreWebView2 core, string script, CancellationToken token) =>
        core.ExecuteScriptAsync(script).AsTask().WaitAsync(TimeSpan.FromSeconds(5), token);

    // The base address for assets turns a link inside the document into a link to another page.
    internal static string? FragmentScript(HtmlAssets? assets, string uri) =>
        assets is not null && uri.StartsWith(assets.BaseUri.AbsoluteUri + "#", StringComparison.Ordinal)
            ? $"location.href = location.href.split('#')[0] + \"{JsonEncodedText.Encode(uri[assets.BaseUri.AbsoluteUri.Length..])}\""
            : null;

    private static async Task FollowFragmentAsync(CoreWebView2 core, string script)
    {
        try
        {
            await RunAsync(core, script, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The preview can close in the meantime.
            Debug.WriteLine(ex);
        }
    }

    private static async Task UpdatePageBackgroundAsync(CoreWebView2 core, bool dark)
    {
        try
        {
            // The page may not have received the new color scheme yet.
            for (var i = 0; i < 20 && await RunAsync(core, PageBackground, CancellationToken.None) != (dark ? "true" : "false"); i++)
            {
                await Task.Delay(50);
            }
        }
        catch (Exception ex)
        {
            // The preview can close in the meantime.
            Debug.WriteLine(ex);
        }
    }

    private static async Task CheckFontAsync(CoreWebView2 core, CancellationToken token)
    {
        for (var i = 0; i < 100; i++)
        {
            switch (await RunAsync(core, "[...document.fonts][0]?.status", token))
            {
                case "\"loaded\"":
                    return;
                case "\"loading\"":
                    await Task.Delay(50, token);
                    break;
                default:
                    // The browser would silently show the samples in another font.
                    throw new InvalidDataException("Unable to load the font.");
            }
        }

        throw new TimeoutException();
    }

    public static async Task<PreviewSession> CreateAsync(Grid staging, PreviewContext context, string html, string detail, string glyph,
        PreviewSize? size, CancellationToken token, byte[]? font = null)
    {
        if (Encoding.UTF8.GetByteCount(html) >= 2_000_000)
        {
            throw new InvalidDataException("Document exceeds the WebView2 string limit.");
        }

        var view = new WebView2 { IsTabStop = false };
        var page = context.Extension.ToLowerInvariant() is ".html" or ".htm" or ".xhtml";
        var markdown = context.Extension.ToLowerInvariant() is ".md" or ".markdown";
        if (!page)
        {
            // Generated documents share the window surface. HTML files keep the browser's page color.
            view.DefaultBackgroundColor = Colors.Transparent;
        }

        if (markdown)
        {
            // Lay out the text at its full column width to measure the height below.
            (view.Width, view.Height) = (MarkdownWidth, MarkdownHeight);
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
            if ((page || markdown) && Path.GetDirectoryName(context.Path) is { } directory)
            {
                assets = new HtmlAssets(directory);
                EnableAssets(core, assets);
            }

            Uri? fontUri = null;
            if (font is not null)
            {
                fontUri = new Uri($"https://{Guid.NewGuid():N}.invalid/font");
                EnableFont(core, fontUri, font);
            }

            var initial = true;
            core.NavigationStarting += (sender, args) =>
            {
                args.Cancel = !initial || !(args.Uri == "about:blank" || args.Uri.StartsWith("data:text/html", StringComparison.Ordinal));
                initial = false;
                if (FragmentScript(assets, args.Uri) is { } script)
                {
                    _ = FollowFragmentAsync(sender, script);
                }
            };

            void OnLoaded(object sender, RoutedEventArgs args) => ApplyTheme(view, args);

            void ApplyTheme(FrameworkElement sender, object args)
            {
                var dark = sender.ActualTheme == ElementTheme.Dark;
                core.Profile.PreferredColorScheme = dark
                    ? CoreWebView2PreferredColorScheme.Dark
                    : CoreWebView2PreferredColorScheme.Light;
                if (page)
                {
                    _ = UpdatePageBackgroundAsync(core, dark);
                }
            }

            AutomationProperties.SetName(view, context.Name);
            view.Loaded += OnLoaded;

            // Keep the current preview visible until navigation has replaced the blank page.
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args) =>
                ready.TrySetResult(args.IsSuccess);

            core.NavigationCompleted += OnNavigationCompleted;
            try
            {
                core.NavigateToString(Header(assets, fontUri) + html);
                if (!await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), token))
                {
                    throw new InvalidDataException("Unable to load the preview document.");
                }
            }
            finally
            {
                core.NavigationCompleted -= OnNavigationCompleted;
            }

            if (page)
            {
                await RunAsync(core, PageBackground, token);
            }
            else if (markdown)
            {
                // Floating images can extend below the box of the body.
                var text = await RunAsync(core,
                    "Math.max(document.body.getBoundingClientRect().height, document.body.scrollHeight)", token);
                size = FitMarkdown(text);
                (view.Width, view.Height) = (double.NaN, double.NaN);
            }
            else if (font is not null)
            {
                await CheckFontAsync(core, token);
            }

            view.IsTabStop = true;
            // Elements that have moved to another parent do not raise this event. The staging area stays in place.
            staging.ActualThemeChanged += ApplyTheme;
            return new PreviewSession(context, () => XamlHost(() => view), () =>
            {
                view.Loaded -= OnLoaded;
                staging.ActualThemeChanged -= ApplyTheme;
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

    internal static PreviewSize? FitMarkdown(string height) =>
        double.TryParse(height, CultureInfo.InvariantCulture, out var value) && value is > 0 and <= MarkdownHeight
            ? new PreviewSize(MarkdownWidth + 16, Math.Max(PreviewSize.Summary.Height, Math.Ceiling(value) + 64), PreviewSizeKind.Text)
            : null;
}
