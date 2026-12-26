using System;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.Web.WebView2.Core;

using WinQuickLook.Components;
using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class CodeViewTests
{
    [Theory]
    [InlineData(CoreWebView2ProcessFailedKind.BrowserProcessExited, true)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessExited, true)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive, true)]
    [InlineData(CoreWebView2ProcessFailedKind.FrameRenderProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.GpuProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.UtilityProcessExited, false)]
    public void OnlyBrowserAndMainRendererFailuresInvalidateTheDocument(CoreWebView2ProcessFailedKind kind, bool invalid) =>
        Assert.Equal(invalid, WebPreview.InvalidatesDocument(kind));

    [Theory]
    [InlineData(".cs", true)]
    [InlineData(".JSON", true)]
    [InlineData(".xml", true)]
    [InlineData(".aspx", true)]
    [InlineData(".xhtml", false)]
    [InlineData(".html", false)]
    [InlineData(".md", false)]
    [InlineData(".markdown", false)]
    [InlineData(".ttf", false)]
    public void OnlyGeneratedSourceDocumentsCanShareViews(string extension, bool expected) =>
        Assert.Equal(expected, DocumentPreviewHandler.IsCode(extension));

    [Fact]
    public async Task OnlyPublishedFilesCountAndTheLastDetachClosesTheView()
    {
        var closes = 0;
        var updates = 0;
        var view = new CodeView(() => throw new NotSupportedException(), (name, html, _) =>
        {
            Assert.Equal(name, html);
            updates++;
            return Task.CompletedTask;
        }, () =>
        {
            closes++;
            return ValueTask.CompletedTask;
        }, () => throw new InvalidOperationException(), () => false, _ => Task.CompletedTask);
        var context = new PreviewContext("a.cs", 10, default, default);
        var first = view.CreateSession(context, "", "", null);
        Assert.Null(first.UpdateContentAsync);
        var detach = first.Attach();
        var canceled = view.CreateSession(context, "", "", null, "ignored");
        await canceled.DisposeAsync();
        var current = first;
        Task? closing = null;
        for (var i = 2; i <= 24; i++)
        {
            Assert.True(view.CanReuse);
            var next = view.CreateSession(context, "", "", null, context.Name);
            Assert.Same(first.CodeView, next.CodeView);
            Assert.NotEqual(current.RenderKey, next.RenderKey);
            await next.UpdateContentAsync!(TestContext.Current.CancellationToken);
            Assert.False(view.CanReuse);
            await next.RevealContentAsync!(TestContext.Current.CancellationToken);
            if (i == 2)
            {
                closing = current.DisposeAsync().AsTask();
                Assert.False(closing.IsCompleted);
            }
            else
            {
                await current.DisposeAsync();
            }

            current = next;
        }

        Assert.Equal(23, updates);
        Assert.False(view.CanReuse);
        await current.DisposeAsync();
        await current.DisposeAsync();
        Assert.Equal(0, closes);
        detach();
        await closing!.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(1, closes);
    }

    [Fact]
    public async Task BusyAndFailedViewsAreNotOfferedForReuse()
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = new CodeView(() => throw new NotSupportedException(), (_, _, _) => finish.Task,
            () => ValueTask.CompletedTask, () => { }, () => false, _ => Task.CompletedTask);
        var context = new PreviewContext("a.cs", 10, default, default);
        await using var first = view.CreateSession(context, "", "", null);
        await using var second = view.CreateSession(context, "", "", null, "new");
        var update = second.UpdateContentAsync!(TestContext.Current.CancellationToken);
        Assert.False(view.CanReuse);
        finish.SetException(new InvalidOperationException());
        await Assert.ThrowsAsync<InvalidOperationException>(() => update);
        Assert.True(view.Failed);
        Assert.False(view.CanReuse);
    }

    [Theory]
    [InlineData("quoted \"text\" with \\ escapes\r\n</script>")]
    [InlineData("日本語\u2028` ${value} \u2029 emoji 🐾")]
    public void BodyReplacementPassesMarkupAsOneStringLiteral(string html)
    {
        var script = WebPreview.StageCode(html);
        var start = script.IndexOf('"');
        var end = script.LastIndexOf('"');
        Assert.Equal(html, JsonSerializer.Deserialize<string>(script[start..(end + 1)]));
        Assert.DoesNotContain("</script>", script);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheCurrentNavigationCanCompleteTheRequest(bool success)
    {
        var previous = new WebPreview.Navigation();
        Assert.True(previous.Start(1, "about:blank"));
        var current = new WebPreview.Navigation();
        current.Complete(1, true);
        var blocked = new WebPreview.Navigation();
        Assert.False(blocked.Start(2, "https://example.invalid"));
        Assert.False(blocked.Start(3, "about:blank"));
        Assert.True(current.Start(3, "about:blank"));
        Assert.False(current.Start(4, "about:blank"));

        previous.Complete(1, true);
        current.Complete(1, true);
        current.Complete(4, false);
        Assert.False(current.Ready.IsCompleted);
        current.Complete(3, success);
        current.Complete(3, !success);
        Assert.Equal(success, await current.Ready);
    }
}
