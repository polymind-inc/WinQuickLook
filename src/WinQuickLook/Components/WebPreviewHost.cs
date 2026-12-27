using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Xaml.Controls;

using WinQuickLook.Preview;

namespace WinQuickLook.Components;

internal sealed record WebDocument(PreviewContext Context, string Html, string Detail, string Glyph,
    PreviewSize? Size = null, byte[]? Font = null)
{
    public bool Code { get; init; }
}

// One host per window. Handlers finish reading and formatting before taking a slot.
internal sealed class WebPreviewHost(Func<WebPreviewHost, WebPreview>? create = null, bool reuseCode = false)
{
    private const int MaxCodeDisplays = 24;

    private sealed class CodeTarget(WebPreview preview, PreviewSession owner)
    {
        public WebPreview Preview { get; } = preview;
        public PreviewSession Owner { get; set; } = owner;
        public int Displays { get; set; } = 1;
    }

    private sealed class CodeTransition(CodeTarget target, WebDocument document) : IPreviewTransition
    {
        public PreviewSession Source { get; } = target.Owner;

        public Task StageAsync(CancellationToken token) =>
            target.Preview.StageCodeAsync(document.Context.Name, document.Html, token);

        public Task ApplyAsync(CancellationToken token) => target.Preview.ApplyCodeAsync(token);

        public void Commit(PreviewSession next)
        {
            var preview = target.Preview;
            preview.RevealCode();
            preview.Invalidated -= Source.Invalidate;
            preview.Invalidated += next.Invalidate;
            target.Owner = next;
            target.Displays++;
        }

        public void Abort() => target.Preview.HideCode();
    }

    private CodeTarget? _code;

    // One visible preview and one replacement, including abandoned initializations.
    private readonly SemaphoreSlim _slots = new(2, 2);
    private Task? _shutdown;
    private Grid? _staging;

    public Grid Staging => _staging ??= new Grid
    {
        IsHitTestVisible = false,
        Opacity = 0,
        AllowFocusOnInteraction = false
    };

    public async ValueTask<PreviewSession> LoadAsync(WebDocument document, CancellationToken token, PreviewSession? current = null)
    {
        token.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_shutdown is not null, this);
        if (Encoding.UTF8.GetByteCount(document.Html) >= 2_000_000)
        {
            throw new InvalidDataException("Document exceeds the WebView2 string limit.");
        }

        // Only generated source markup is origin-independent. Never transfer
        // an asset handler or a font between files.
        var code = reuseCode && document.Code && document.Font is null;
        if (code && current is { IsAttached: true, IsInvalidated: false } &&
            _code is { Displays: < MaxCodeDisplays } target && target.Owner == current)
        {
            return new PreviewSession(document.Context, target.Preview.Render)
            {
                Glyph = document.Glyph,
                Detail = document.Detail,
                PreferredSize = document.Size,
                Transition = new CodeTransition(target, document)
            };
        }

        if (!await _slots.WaitAsync(TimeSpan.FromSeconds(10), token))
        {
            throw new TimeoutException();
        }

        WebPreview? preview = null;
        try
        {
            token.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_shutdown is not null, this);
            preview = create?.Invoke(this) ?? new WebPreview(this);
            // Keep the generated styles inside the replaceable body.
            if (code)
            {
                document = document with { Html = "<body>" + document.Html };
            }

            var size = await preview.LoadAsync(document, token);
            token.ThrowIfCancellationRequested();
            var session = new PreviewSession(document.Context, preview.Render, () => ReleaseAsync(preview))
            {
                Glyph = document.Glyph,
                Detail = document.Detail,
                PreferredSize = size
            };
            preview.Invalidated += session.Invalidate;
            if (preview.IsInvalidated)
            {
                session.Invalidate();
            }
            else if (code)
            {
                _code = new CodeTarget(preview, session);
            }

            return session;
        }
        catch
        {
            _ = ReleaseAsync(preview);
            throw;
        }
    }

    private async ValueTask ReleaseAsync(WebPreview? preview)
    {
        try
        {
            if (preview is not null)
            {
                if (_code?.Preview == preview)
                {
                    _code = null;
                }

                await preview.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        finally
        {
            _slots.Release();
        }
    }

    public Task ShutdownAsync() => _shutdown ??= Task.WhenAll(_slots.WaitAsync(), _slots.WaitAsync());
}
