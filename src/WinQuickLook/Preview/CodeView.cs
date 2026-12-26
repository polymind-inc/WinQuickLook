using System;
using System.Threading.Tasks;

using Microsoft.UI.Reactor.Core;

namespace WinQuickLook.Preview;

// The current session is the only source of reuse. A new session can share
// its host while the previous session is still waiting for visual detachment.
internal sealed class CodeView(Func<Element> render, Func<string, string, Task> update, Func<ValueTask> close)
{
    internal const int DisplayLimit = 24;
    private int _references;
    private int _displays;
    private bool _updating;
    public bool Failed { get; private set; }

    public string HostKey { get; } = Guid.NewGuid().ToString("N");

    public bool CanReuse => !Failed && !_updating && _references > 0 && _displays is > 0 and < DisplayLimit;

    public PreviewSession CreateSession(PreviewContext context, string detail, string glyph, PreviewSize? size, string? html = null)
    {
        _references++;
        return new PreviewSession(context, render, ReleaseAsync)
        {
            CodeView = this,
            Detail = detail,
            Glyph = glyph,
            PreferredSize = size,
            OnPublish = () => PublishAsync(context.Name, html)
        };
    }

    private async Task PublishAsync(string name, string? html)
    {
        _displays++;
        if (html is null)
        {
            // The first document is already loaded in the staging area.
            return;
        }

        _updating = true;
        try
        {
            await update(name, html);
        }
        catch
        {
            Failed = true;
            throw;
        }
        finally
        {
            _updating = false;
        }
    }

    private ValueTask ReleaseAsync() => --_references == 0 ? close() : ValueTask.CompletedTask;
}
