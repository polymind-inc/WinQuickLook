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
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;

using WinQuickLook.Preview;

using static Microsoft.UI.Reactor.Factories;

namespace WinQuickLook.Components;

internal sealed class WebPreview
{
    internal readonly record struct Document(PreviewContext Context, string Html, string Detail, string Glyph,
        PreviewSize? Size = null, bool Code = false, byte[]? Font = null);

    // Shared by document and font previews in one window.
    internal sealed class Host
    {
        private Grid? _staging;

        public Grid Staging => _staging ??= new Grid
        {
            IsHitTestVisible = false,
            Opacity = 0,
            AllowFocusOnInteraction = false
        };

        // One replacement alongside the mounted view. Canceled initializations
        // still occupy a slot until their controller can be closed.
        public SemaphoreSlim Slots { get; } = new(2, 2);

        public async Task WaitForCleanupAsync()
        {
            // Each load owns its slot from before construction through Close,
            // including deferred cleanup after cancellation or timeout.
            await Task.WhenAll(Slots.WaitAsync(), Slots.WaitAsync());
            Slots.Release(2);
        }
    }

    private readonly WebView2 _view = new();
    private bool _failed;

    private static void Configure(CoreWebView2 core)
    {
        core.Settings.IsScriptEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, args) => args.Cancel = true;
    }

    // WebView2 automatically restarts GPU and utility processes.
    internal static bool InvalidatesDocument(CoreWebView2ProcessFailedKind kind) => kind is
        CoreWebView2ProcessFailedKind.BrowserProcessExited or
        CoreWebView2ProcessFailedKind.RenderProcessExited or
        CoreWebView2ProcessFailedKind.RenderProcessUnresponsive;

    internal sealed class Navigation
    {
        private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _started;
        private ulong? _id;

        public Task<bool> Ready => _ready.Task;

        public bool Start(ulong id, string uri)
        {
            if (_started)
            {
                return false;
            }

            _started = true;
            if (uri != "about:blank" && !uri.StartsWith("data:text/html", StringComparison.Ordinal))
            {
                return false;
            }

            _id = id;
            return true;
        }

        public void Complete(ulong id, bool success)
        {
            if (id == _id)
            {
                _ready.TrySetResult(success);
            }
        }
    }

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

    public static async Task<PreviewSession> CreateAsync(Host host, Document document, CancellationToken token, CodeView? current = null)
    {
        var (context, html, detail, glyph, size, code, _) = document;
        if (Encoding.UTF8.GetByteCount(html) >= 2_000_000)
        {
            throw new InvalidDataException("Document exceeds the WebView2 string limit.");
        }

        if (code && current is { CanReuse: true })
        {
            return current.CreateSession(context, detail, glyph, size, html);
        }

        if (!await host.Slots.WaitAsync(TimeSpan.FromSeconds(10), token))
        {
            throw new TimeoutException();
        }

        WebPreview preview;
        try
        {
            token.ThrowIfCancellationRequested();
            preview = new WebPreview();
        }
        catch
        {
            host.Slots.Release();
            throw;
        }

        return await preview.LoadAsync(host, document, token);
    }

    private async Task<PreviewSession> LoadAsync(Host host, Document document, CancellationToken token)
    {
        var (context, html, detail, glyph, size, code, font) = document;
        var view = _view;
        Task initialization = Task.CompletedTask;
        Action? unsubscribe = null;
        ValueTask CloseAsync() => new(CloseAfterInitializationAsync(initialization, view.Close, host.Slots, unsubscribe));

        var page = context.Extension.ToLowerInvariant() is ".html" or ".htm" or ".xhtml";
        var markdown = context.Extension.ToLowerInvariant() is ".md" or ".markdown";
        try
        {
            view.IsTabStop = false;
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

            var staging = host.Staging;
            staging.Children.Add(view);
            initialization = view.EnsureCoreWebView2Async().AsTask();
            await initialization.WaitAsync(TimeSpan.FromSeconds(10), token);
            token.ThrowIfCancellationRequested();
            var core = view.CoreWebView2;
            Configure(core);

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

            var navigation = new Navigation();
            void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
            {
                args.Cancel = !navigation.Start(args.NavigationId, args.Uri);
                if (FragmentScript(assets, args.Uri) is { } script)
                {
                    _ = FollowFragmentAsync(sender, script);
                }
            }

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

            void OnProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args) =>
                _failed |= InvalidatesDocument(args.ProcessFailedKind);

            AutomationProperties.SetName(view, context.Name);
            unsubscribe = () =>
            {
                view.Loaded -= OnLoaded;
                staging.ActualThemeChanged -= ApplyTheme;
                core.NavigationStarting -= OnNavigationStarting;
                core.ProcessFailed -= OnProcessFailed;
            };
            view.Loaded += OnLoaded;
            core.NavigationStarting += OnNavigationStarting;
            core.ProcessFailed += OnProcessFailed;
            if (code)
            {
                // Keep even the first document's generated styles inside the replaceable body.
                html = "<body>" + html;
            }

            void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args) =>
                navigation.Complete(args.NavigationId, args.IsSuccess);

            core.NavigationCompleted += OnNavigationCompleted;
            try
            {
                core.NavigateToString(Header(assets, fontUri) + html);
                if (!await navigation.Ready.WaitAsync(TimeSpan.FromSeconds(10), token))
                {
                    throw new InvalidDataException("Unable to load the preview document.");
                }
            }
            finally
            {
                core.NavigationCompleted -= OnNavigationCompleted;
            }

            if (_failed)
            {
                throw new InvalidDataException("The preview process failed.");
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

            token.ThrowIfCancellationRequested();
            view.IsTabStop = true;
            // Elements that have moved to another parent do not raise this event. The staging area stays in place.
            staging.ActualThemeChanged += ApplyTheme;

            if (code)
            {
                var source = new CodeView(() => XamlHost(() => view), UpdateCodeAsync, CloseAsync,
                    () => view.Visibility = Visibility.Collapsed, () => _failed, RevealCodeAsync);
                return source.CreateSession(context, detail, glyph, size);
            }

            return new PreviewSession(context, () => XamlHost(() => view), CloseAsync)
            { Glyph = glyph, Detail = detail, PreferredSize = size };
        }
        catch
        {
            // Canceling or timing out the wait does not stop controller creation.
            // Detach immediately, but let the UI thread close the eventual controller.
            _ = CloseAsync();
            throw;
        }
        finally
        {
            host.Staging.Children.Remove(view);
        }
    }

    internal static async Task CloseAfterInitializationAsync(Task initialization, Action close, SemaphoreSlim slots,
        Action? unsubscribe = null)
    {
        await initialization.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        try
        {
            unsubscribe?.Invoke();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }

        try
        {
            close();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        finally
        {
            slots.Release();
        }
    }

    private async Task UpdateCodeAsync(string name, string html, CancellationToken token)
    {
        var core = _view.CoreWebView2;
        if (_failed || core.CanGoBack || core.CanGoForward ||
            await RunAsync(core, StageCode(html), token) != "true" || _failed)
        {
            throw new InvalidDataException("Unable to stage the source preview.");
        }

        token.ThrowIfCancellationRequested();
        // The old document stays visible until staging completes. Mask it
        // in the same WinUI commit that changes the title, without suspending
        // the renderer or taking a full-window bitmap on each switch.
        _view.Opacity = 0;
        _view.IsHitTestVisible = false;
        _view.IsTabStop = false;
        AutomationProperties.SetName(_view, name);
    }

    private async Task RevealCodeAsync(CancellationToken token)
    {
        // Reactor has committed the new title. Let WinUI render it before
        // the WebView can display or accept input for the new document.
        var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnRendering(object? sender, object args) => frame.TrySetResult();
        CompositionTarget.Rendering += OnRendering;
        try
        {
            await frame.Task.WaitAsync(TimeSpan.FromSeconds(1), token);
        }
        finally
        {
            CompositionTarget.Rendering -= OnRendering;
        }

        token.ThrowIfCancellationRequested();
        if (_failed || await RunAsync(_view.CoreWebView2, CommitCode, token) != "true" || _failed)
        {
            throw new InvalidDataException("Unable to commit the source preview.");
        }

        token.ThrowIfCancellationRequested();
        _view.Opacity = 1;
        _view.IsHitTestVisible = true;
        _view.IsTabStop = true;
    }

    // Keep the new markup and styles outside the live document. Only
    // generated source previews use this private staging slot.
    internal static string StageCode(string html) => $$"""
        (() => {
            const template = document.createElement('template');
            template.innerHTML = "{{JsonEncodedText.Encode(html)}}";
            window[Symbol.for('pendingCode')] = template;
            // Reusing nodes must not anchor the next file to a line in this one.
            document.documentElement.style.overflowAnchor = 'none';
            document.documentElement.inert = true;
            return true;
        })()
        """;

    internal const string CommitCode = """
        (() => {
            const key = Symbol.for('pendingCode');
            const template = window[key];
            delete window[key];
            if (!template) return false;
            function patch(parent, source) {
                let current = parent.firstChild;
                for (const node of Array.from(source.childNodes)) {
                    if (!current) {
                        parent.appendChild(node);
                        continue;
                    }
                    const next = current.nextSibling;
                    if (node.nodeName !== current.nodeName || node.className !== current.className) {
                        current.replaceWith(node);
                    } else if (node.nodeType === Node.TEXT_NODE) {
                        if (current.data !== node.data) current.data = node.data;
                    } else if (!current.isEqualNode(node)) {
                        patch(current, node);
                    }
                    current = next;
                }
                while (current) {
                    const next = current.nextSibling;
                    current.remove();
                    current = next;
                }
            }
            window.getSelection().removeAllRanges();
            window.scrollTo(0, 0);
            patch(document.body, template.content);
            document.documentElement.inert = false;
            window.scrollTo({ top: 0, left: 0, behavior: 'instant' });
            return !window.scrollX && !window.scrollY && !window.getSelection().rangeCount;
        })()
        """;

    internal static PreviewSize? FitMarkdown(string height) =>
        double.TryParse(height, CultureInfo.InvariantCulture, out var value) && value is > 0 and <= MarkdownHeight
            ? new PreviewSize(MarkdownWidth + 16, Math.Max(PreviewSize.Summary.Height, Math.Ceiling(value) + 64), PreviewSizeKind.Text)
            : null;
}
