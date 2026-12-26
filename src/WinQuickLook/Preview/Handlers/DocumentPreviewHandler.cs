using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using ColorCode;
using ColorCode.Styling;

using Markdig;

using Microsoft.UI.Xaml.Controls;

using WinQuickLook.Components;

namespace WinQuickLook.Preview.Handlers;

internal sealed class DocumentPreviewHandler(Func<CodeView?>? currentCodeView = null) : IPreviewHandler
{
    // Raw HTML has the same limits as an HTML file. WebPreview blocks its scripts and network access.
    private static readonly Lazy<MarkdownPipeline> s_markdown = new(() => new MarkdownPipelineBuilder()
        .UsePipeTables().UseTaskLists().UseEmphasisExtras().Build());

    private Grid? _staging;
    // At replacement the old visual can still be attached while the new one
    // initializes. Bound this overlap even if selections arrive faster than detach.
    private readonly SemaphoreSlim _codeSlots = new(2, 2);

    public Grid Staging => _staging ??= new Grid
    {
        IsHitTestVisible = false,
        Opacity = 0,
        AllowFocusOnInteraction = false
    };

    public bool CanHandle(PreviewContext context) => context.Size is > 0 and <= TextPreviewHandler.MaxBytes &&
        Supports(context.Extension);

    internal static bool Supports(string extension) =>
        extension.ToLowerInvariant() is ".md" or ".markdown" or ".html" or ".htm" or ".xhtml" ||
        IsCode(extension);

    internal static bool IsCode(string extension) => IsServerSource(extension) || Language(extension) is not null;

    internal static string Glyph(string extension) => extension.ToLowerInvariant() switch
    {
        ".html" or ".htm" or ".xhtml" => "\uE774",
        ".md" or ".markdown" => "\uE8A5",
        _ => "\uE943"
    };

    private static bool IsServerSource(string extension) => extension.ToLowerInvariant() is
        ".asp" or ".aspx" or ".asax" or ".asmx" or ".ascx" or ".master";

    public async ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
    {
        var code = IsCode(context.Extension);
        var (html, detail, size) = await Task.Run(async () =>
        {
            var (text, encoding, truncated) = await TextPreviewHandler.ReadAsync(context.Path, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (truncated)
            {
                throw new InvalidDataException("Use the bounded text preview for large documents.");
            }

            var document = Format(context.Extension, text);
            return (document.Html, $"{document.Kind} · {encoding}",
                code ? TextPreviewHandler.FitText(text, wrap: false) : null);
        }, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        return await WebPreview.CreateAsync(Staging, context, html, detail, Glyph(context.Extension), size, cancellationToken,
            codeSlots: code ? _codeSlots : null, current: code ? currentCodeView?.Invoke() : null);
    }

    internal static (string Kind, string Html) Format(string extension, string text)
    {
        if (extension.ToLowerInvariant() is ".md" or ".markdown")
        {
            return ("Markdown", Surface + DocumentStyles + Markdown.ToHtml(text, s_markdown.Value));
        }

        if (IsServerSource(extension))
        {
            return ("ASP", $"{Surface}{CodeStyles}<main><pre>{WebUtility.HtmlEncode(text)}</pre></main>");
        }

        if (Language(extension) is not { } language)
        {
            return ("HTML", text);
        }

        // Source maps, configuration files and build scripts can also be plain text.
        if (language == Languages.Xml && !text.AsSpan().TrimStart().StartsWith("<"))
        {
            throw new InvalidDataException("Use the plain text preview for non-XML content.");
        }

        var formatter = new HtmlClassFormatter(StyleDictionary.DefaultLight);
        var dark = new HtmlClassFormatter(StyleDictionary.DefaultDark).GetCSSString();
        var code = formatter.GetHtmlString(text, language);
        var lines = string.Join('\n', Enumerable.Range(1, text.Count(c => c == '\n') + 1));
        var css = formatter.GetCSSString();
        return (extension.Equals(".json", StringComparison.OrdinalIgnoreCase) ? "JSON" : language.Name,
            $"<style>{css} @media(prefers-color-scheme:dark){{{dark}}}</style>{Surface}{CodeStyles}<main><pre class='lines'>{lines}</pre>{code}</main>");
    }

    private static ILanguage? Language(string extension) => extension.ToLowerInvariant() switch
    {
        ".cs" or ".csx" => Languages.CSharp,
        ".cpp" or ".cc" or ".c" or ".h" or ".hpp" => Languages.Cpp,
        ".css" => Languages.Css,
        ".fs" or ".fsx" => Languages.FSharp,
        ".java" => Languages.Java,
        ".js" or ".cjs" or ".mjs" or ".json" => Languages.JavaScript,
        ".php" => Languages.Php,
        ".ps1" or ".psm1" or ".psd1" => Languages.PowerShell,
        ".py" or ".pyw" => Languages.Python,
        ".sql" => Languages.Sql,
        ".ts" or ".tsx" => Languages.Typescript,
        ".vue" => Languages.Html,
        ".vb" => Languages.VbDotNet,
        ".xml" or ".xaml" or ".csproj" or ".xsl" or ".xslt" or ".xsd" or ".manifest" or ".config" or ".addin" or
            ".xshd" or ".wxs" or ".wxi" or ".wxl" or ".proj" or ".vbproj" or ".ilproj" or ".booproj" or ".build" or
            ".xfrm" or ".targets" or ".xpt" or ".xft" or ".map" or ".wsdl" or ".disco" or ".ps1xml" or ".nuspec" => Languages.Xml,
        _ => null
    };

    // LayerFillColorDefault over SolidBackgroundFillColorBase, to match the native previews. The color has to be opaque.
    // WebView2 paints its own color behind a transparent document and does not update it when the theme changes.
    internal const string Surface = "<style>html { color-scheme:light dark; background:light-dark(#f9f9f9,#272727) }</style>";

    private const string CodeStyles = """
        <style>
        :root { color-scheme: light dark }
        body { margin:0; background:none; color:light-dark(#1b1b1b,#ffffff) }
        main div { background:none !important; color:inherit !important }
        main { display:flex; width:max-content; padding:16px 24px 24px 0 }
        pre { margin:0; font:14px/22px Consolas,monospace; tab-size:4 }
        .lines { user-select:none; min-width:3ch; text-align:right; margin-right:18px; padding:0 14px;
                 color:light-dark(#5d5d5d,#c5c5c5); border-right:1px solid light-dark(#0000000f,#ffffff15) }
        </style>
        """;

    private const string DocumentStyles = """
        <style>
        :root { color-scheme: light dark; --accent:#0067ad }
        @media(prefers-color-scheme:dark) { :root { --accent:#70cbff } }
        body { font:15px/1.6 "Segoe UI Variable Text","Segoe UI",sans-serif; max-width:800px;
               padding:24px 32px; margin:auto; overflow-wrap:anywhere }
        h1,h2,h3 { font-weight:600; line-height:1.3; margin:1.1em 0 .4em }
        h1 { font-size:28px } h2 { font-size:21px } body > :first-child { margin-top:0 }
        p { margin:.65em 0 } a { color:var(--accent) } img { max-width:100% }
        pre,code { background:#8882; border-radius:5px; font:14px/1.6 Consolas,monospace }
        pre { overflow:auto; padding:12px 16px } code { padding:2px 4px } pre code { background:none; padding:0 }
        kbd { background:#8881; border:1px solid #8886; border-radius:4px; padding:1px 5px; font:13px/1.4 Consolas,monospace }
        blockquote { border-left:3px solid var(--accent); padding:2px 16px; margin:1em 0; background:#8881 }
        table { border-collapse:collapse } td,th { border:1px solid #8886; padding:5px 12px }
        th { background:#8881 } ul,ol { padding-left:24px }
        </style>
        """;
}
