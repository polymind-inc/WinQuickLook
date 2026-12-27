using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor.Core;

namespace WinQuickLook.Preview;

// The current session is the only source of reuse. A new session can share
// its host while the previous session is still waiting for visual detachment.
internal sealed class CodeView(Func<Element> render, Func<string, string, CancellationToken, Task> update,
    Func<ValueTask> close, Action hide, WebNavigation navigation, Func<CancellationToken, Task> reveal)
{
    internal const int DisplayLimit = 24;
    private int _references;
    // A new view already contains its first document when it leaves staging.
    private int _displays = 1;
    private enum State { Ready, Updating, Retired }
    private State _state;

    // The browser or renderer can fail while the published document is idle.
    public bool Failed => _state == State.Retired || navigation.Failed;

    public string HostKey { get; } = Guid.NewGuid().ToString("N");

    public bool CanReuse => _state == State.Ready && _references > 0 && _displays < DisplayLimit && !navigation.Failed;

    public void Retire()
    {
        if (_state != State.Retired)
        {
            _state = State.Retired;
            hide();
        }
    }

    public PreviewSession CreateSession(PreviewContext context, string detail, string glyph, PreviewSize? size, string? html = null)
    {
        _references++;
        return new PreviewSession(context, render, ReleaseAsync, html)
        {
            CodeView = this,
            Navigation = navigation,
            Detail = detail,
            Glyph = glyph,
            PreferredSize = size
        };
    }

    public async Task StageAsync(string name, string html, CancellationToken token)
    {
        _state = State.Updating;
        try
        {
            await update(name, html, token);
            token.ThrowIfCancellationRequested();
        }
        catch
        {
            Retire();
            throw;
        }
    }

    public async Task RevealAsync(CancellationToken token)
    {
        await reveal(token);
        token.ThrowIfCancellationRequested();
        if (_state == State.Updating)
        {
            _state = State.Ready;
            _displays++;
        }
    }

    private ValueTask ReleaseAsync() => --_references == 0 ? close() : ValueTask.CompletedTask;
}
