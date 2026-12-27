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
    PreviewSize? Size = null, byte[]? Font = null);

// One host per window. Handlers finish reading and formatting before taking a slot.
internal sealed class WebPreviewHost(Func<WebPreviewHost, WebPreview>? create = null)
{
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

    public async ValueTask<PreviewSession> LoadAsync(WebDocument document, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_shutdown is not null, this);
        if (Encoding.UTF8.GetByteCount(document.Html) >= 2_000_000)
        {
            throw new InvalidDataException("Document exceeds the WebView2 string limit.");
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
