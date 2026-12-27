using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;

namespace WinQuickLook.Components;

internal partial class WebPreview
{
    internal virtual async Task StageCodeAsync(string name, string html, CancellationToken token)
    {
        var view = _view!;
        var core = _core!;
        if (IsInvalidated || core.CanGoBack || core.CanGoForward ||
            await RunAsync(core, StageCode(html), token) != "true" || IsInvalidated)
        {
            throw new InvalidDataException("Unable to stage the source preview.");
        }

        token.ThrowIfCancellationRequested();
        // The old document stays visible until staging completes. Mask it
        // in the same WinUI commit that changes the title, without suspending
        // the renderer or taking a full-window bitmap on each switch.
        view.Opacity = 0;
        view.IsHitTestVisible = false;
        view.IsTabStop = false;
        AutomationProperties.SetName(view, name);
    }

    internal virtual async Task ApplyCodeAsync(CancellationToken token)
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
        if (IsInvalidated || await RunAsync(_core!, CommitCode, token) != "true" || IsInvalidated)
        {
            throw new InvalidDataException("Unable to commit the source preview.");
        }
    }

    internal virtual void HideCode()
    {
        if (_view is { } view)
        {
            view.Visibility = Visibility.Collapsed;
        }
    }

    internal virtual void RevealCode()
    {
        _view!.Opacity = 1;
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
}
