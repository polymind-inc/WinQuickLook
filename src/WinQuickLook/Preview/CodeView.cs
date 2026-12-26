using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor.Core;

namespace WinQuickLook.Preview;

// The current session is the only source of reuse. A new session can share
// its host while the previous session is still waiting for visual detachment.
internal sealed class CodeView(Func<Element> render, Func<string, string, CancellationToken, Task> update,
    Func<ValueTask> close, Action hide, Func<bool> processFailed, Func<CancellationToken, Task> reveal)
{
    internal const int DisplayLimit = 24;
    private int _references;
    // A new view already contains its first document when it leaves staging.
    private int _displays = 1;
    private bool _updating;
    private bool _retired;

    // The browser or renderer can fail while the published document is idle.
    public bool Failed => _retired || processFailed();

    public string HostKey { get; } = Guid.NewGuid().ToString("N");

    public bool CanReuse => !Failed && !_updating && _references > 0 && _displays < DisplayLimit;

    public void Retire()
    {
        _retired = true;
        hide();
    }

    public PreviewSession CreateSession(PreviewContext context, string detail, string glyph, PreviewSize? size, string? html = null)
    {
        _references++;
        return new PreviewSession(context, render, ReleaseAsync)
        {
            CodeView = this,
            Detail = detail,
            Glyph = glyph,
            PreferredSize = size,
            UpdateContentAsync = html is null ? null : token => UpdateAsync(context.Name, html, token),
            RevealContentAsync = html is null ? null : RevealAsync
        };
    }

    private async Task UpdateAsync(string name, string html, CancellationToken token)
    {
        _updating = true;
        try
        {
            await update(name, html, token);
            token.ThrowIfCancellationRequested();
        }
        catch
        {
            _retired = true;
            throw;
        }
    }

    private async Task RevealAsync(CancellationToken token)
    {
        await reveal(token);
        token.ThrowIfCancellationRequested();
        _updating = false;
        _displays++;
    }

    private ValueTask ReleaseAsync() => --_references == 0 ? close() : ValueTask.CompletedTask;
}
