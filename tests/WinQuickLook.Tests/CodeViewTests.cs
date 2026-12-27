using System;
using System.Text.Json;
using System.Threading;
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
    [InlineData(false)]
    [InlineData(true)]
    public async Task NavigationCleanupUnsubscribesBeforeClosingEvenIfRemovalFails(bool failRemoval)
    {
        using var slots = new SemaphoreSlim(0, 1);
        var events = new System.Collections.Generic.List<string>();
        await WebPreview.CloseAfterInitializationAsync(Task.CompletedTask, () => events.Add("close"), slots, () =>
        {
            events.Add("unsubscribe");
            if (failRemoval)
            {
                throw new InvalidOperationException();
            }
        });

        Assert.Equal(["unsubscribe", "close"], events);
        Assert.Equal(1, slots.CurrentCount);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AbandonedInitializationHoldsItsSlotUntilClosed(bool failInitialization, bool failClose)
    {
        using var slots = new SemaphoreSlim(0, 1);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closes = 0;
        var cleanup = WebPreview.CloseAfterInitializationAsync(ready.Task, () =>
        {
            closes++;
            if (failClose)
            {
                throw new InvalidOperationException();
            }
        }, slots);

        Assert.False(cleanup.IsCompleted);
        Assert.Equal(0, closes);
        Assert.Equal(0, slots.CurrentCount);
        if (failInitialization)
        {
            ready.SetException(new InvalidOperationException());
        }
        else
        {
            ready.SetResult();
        }

        await cleanup.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(1, closes);
        Assert.Equal(1, slots.CurrentCount);
    }

    [Fact]
    public async Task RepeatedCancellationsCannotReuseAnInitializingSlot()
    {
        var slots = new DocumentPreviewHandler().WebHost.Slots;
        var token = TestContext.Current.CancellationToken;
        Assert.True(await slots.WaitAsync(0, token));
        Assert.True(await slots.WaitAsync(0, token));
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closes = 0;
        var one = WebPreview.CloseAfterInitializationAsync(first.Task, () => closes++, slots);
        var two = WebPreview.CloseAfterInitializationAsync(second.Task, () => closes++, slots);
        Assert.False(await slots.WaitAsync(0, token));

        second.SetCanceled(token);
        await two.WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.Equal(1, closes);
        Assert.Equal(1, slots.CurrentCount);
        first.SetResult();
        await one.WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.Equal(2, closes);
        Assert.Equal(2, slots.CurrentCount);
    }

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
        var view = TestCodeView.Create((name, html, _) =>
        {
            Assert.Equal(name, html);
            updates++;
            return Task.CompletedTask;
        }, close: () => closes++, hide: () => throw new InvalidOperationException());
        var context = new PreviewContext("a.cs", 10, default, default);
        var first = view.CreateSession(context, "", "", null);
        Assert.Null(first.TakePendingCode());
        var detach = first.Attach();
        var canceled = view.CreateSession(context, "", "", null, "ignored");
        await canceled.DisposeAsync();
        Assert.Null(canceled.TakePendingCode());
        var current = first;
        Task? closing = null;
        for (var i = 2; i <= 24; i++)
        {
            Assert.True(view.CanReuse);
            var next = view.CreateSession(context, "", "", null, context.Name);
            Assert.Same(first.CodeView, next.CodeView);
            Assert.NotEqual(current.RenderKey, next.RenderKey);
            await view.StageAsync(context.Name, next.TakePendingCode()!, TestContext.Current.CancellationToken);
            Assert.False(view.CanReuse);
            await view.RevealAsync(TestContext.Current.CancellationToken);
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
    public async Task LateRevealCannotReactivateARetiredView()
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hidden = 0;
        var view = TestCodeView.Create(reveal: _ => finish.Task, hide: () => hidden++);
        var context = new PreviewContext("a.cs", 10, default, default);
        await using var first = view.CreateSession(context, "", "", null);
        var token = TestContext.Current.CancellationToken;
        await view.StageAsync(context.Name, "next", token);
        var revealing = view.RevealAsync(token);
        view.Retire();
        finish.SetResult();
        await revealing;
        view.Retire();

        Assert.Equal(1, hidden);
        Assert.True(view.Failed);
        Assert.False(view.CanReuse);
    }

    [Fact]
    public async Task BusyAndFailedViewsAreNotOfferedForReuse()
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = TestCodeView.Create((_, _, _) => finish.Task);
        var context = new PreviewContext("a.cs", 10, default, default);
        await using var first = view.CreateSession(context, "", "", null);
        await using var second = view.CreateSession(context, "", "", null, "new");
        var update = view.StageAsync(context.Name, second.TakePendingCode()!, TestContext.Current.CancellationToken);
        Assert.False(view.CanReuse);
        finish.SetException(new InvalidOperationException());
        await Assert.ThrowsAsync<InvalidOperationException>(() => update);
        Assert.True(view.Failed);
        Assert.False(view.CanReuse);
    }

    [Fact]
    public async Task PendingMarkupBelongsToOneSessionAndCanOnlyBeTakenOnce()
    {
        var view = TestCodeView.Create();
        var context = new PreviewContext("a.cs", 10, default, default);
        await using var first = view.CreateSession(context, "", "", null, "first");
        await using var second = view.CreateSession(context, "", "", null, "second");

        Assert.Equal("second", second.TakePendingCode());
        Assert.Null(second.TakePendingCode());
        Assert.Equal("first", first.TakePendingCode());
        Assert.Null(first.TakePendingCode());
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

    [Fact]
    public async Task ProcessFailureEndsNavigationWithoutWaitingForCompletion()
    {
        var navigation = new WebNavigation();
        Assert.True(navigation.Start(1, "about:blank"));
        navigation.ProcessFailed();
        Assert.False(await navigation.Ready.WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
        navigation.Complete(1, true);
        Assert.False(await navigation.Ready);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheCurrentNavigationCanCompleteTheRequest(bool success)
    {
        var previous = new WebNavigation();
        Assert.True(previous.Start(1, "about:blank"));
        var current = new WebNavigation();
        current.Complete(1, true);
        var blocked = new WebNavigation();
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
