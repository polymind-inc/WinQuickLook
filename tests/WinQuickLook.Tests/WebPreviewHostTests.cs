using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Web.WebView2.Core;

using WinQuickLook.Components;
using WinQuickLook.Preview;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class WebPreviewHostTests
{
    private static readonly string s_file = typeof(WebPreviewHostTests).Assembly.Location;
    private static readonly WebDocument s_document = new(new("test.cs", 42, default, default), "test", "C#", "");

    [Theory]
    [InlineData(0x80010108u, false, 2)]
    [InlineData(0x80010007u, true, 2)]
    [InlineData(0x80010012u, false, 2)]
    [InlineData(0x800706BAu, true, 2)]
    [InlineData(0x8007042Bu, true, 2)]
    [InlineData(0x80070002u, true, 1)]
    [InlineData(0x80070005u, false, 1)]
    [InlineData(0x8007139Fu, true, 1)]
    [InlineData(0x80004005u, false, 1)]
    public async Task ClassifiesInitializationErrorsBeforeProcessNotifications(uint result, bool asynchronous, int expected)
    {
        var error = new COMException("Initialization failed", unchecked((int)result));
        var handler = new Handler(() => asynchronous ? Task.FromException(error) : throw error);
        var service = new PreviewService(handler);
        await service.ShowAsync(s_file);

        Assert.True(service.Failed);
        Assert.Equal(expected, handler.Created);
        Assert.Equal(expected, handler.Closed);
    }

    [Theory]
    [InlineData(CoreWebView2ProcessFailedKind.BrowserProcessExited, true)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessExited, true)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive, true)]
    [InlineData(CoreWebView2ProcessFailedKind.FrameRenderProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.GpuProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.UtilityProcessExited, false)]
    public async Task OnlyDocumentLossInterruptsNavigation(CoreWebView2ProcessFailedKind kind, bool fatal)
    {
        var started = new TaskCompletionSource<WebPreview>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Handler(navigate: async (view, token) =>
        {
            if (started.TrySetResult(view))
            {
                await Task.Delay(Timeout.Infinite, token);
            }
        });
        var service = new PreviewService(handler);
        var opening = service.ShowAsync(s_file);
        var view = await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        view.ProcessFailed(kind);
        view.ProcessFailed(kind);
        if (!fatal)
        {
            Assert.False(view.IsInvalidated);
            Assert.False(opening.IsCompleted);
            await service.CloseAsync();
        }

        await opening.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(fatal ? 2 : 1, handler.Created);
        Assert.Equal(fatal, service.Session is not null);
        Assert.Equal(1, handler.Closed);
        await service.CloseAsync();
        Assert.Equal(handler.Created, handler.Closed);
    }

    [Fact]
    public async Task ProcessLossInterruptsInitializationButWaitsToCloseTheAbandonedControl()
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var handler = new Handler(() => ++attempts == 1 ? finish.Task : Task.CompletedTask);
        var service = new PreviewService(handler);
        var load = service.ShowAsync(s_file);
        var first = await handler.First.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        first.ProcessFailed(CoreWebView2ProcessFailedKind.BrowserProcessExited);
        await load.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.NotNull(service.Session);
        Assert.Equal(2, handler.Created);
        Assert.Equal(0, handler.Closed);
        await service.CloseAsync();
        var shutdown = handler.Host.ShutdownAsync();
        Assert.False(shutdown.IsCompleted);
        Assert.Equal(1, handler.Closed);
        finish.SetResult();
        await shutdown.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, handler.Closed);
    }

    [Fact]
    public async Task SelectionCancellationWinsOverProcessLoss()
    {
        using var selection = new CancellationTokenSource();
        var handler = new Handler(navigate: (view, token) =>
        {
            view.ProcessFailed(CoreWebView2ProcessFailedKind.RenderProcessExited);
            selection.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });
        var load = handler.Host.LoadAsync(s_document, selection.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load.AsTask());
        Assert.Equal(1, handler.Created);
        Assert.Equal(1, handler.Closed);
    }

    [Fact]
    public async Task TimeoutIsNotEvidenceOfProcessLoss()
    {
        var handler = new Handler(() => Task.FromException(new TimeoutException()));
        var service = new PreviewService(handler);
        await service.ShowAsync(s_file);
        Assert.True(service.Failed);
        Assert.Equal(1, handler.Created);
        Assert.Equal(1, handler.Closed);
    }

    [Fact]
    public async Task CanceledInitializationsHoldBothSlotsUntilClosedEvenWhenTheyFail()
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Handler(() => finish.Task);
        for (var i = 0; i < 3; i++)
        {
            using var cancel = new CancellationTokenSource();
            var load = handler.Host.LoadAsync(s_document, cancel.Token).AsTask();
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        }

        Assert.Equal(2, handler.Created);
        Assert.Equal(0, handler.Closed);
        var shutdown = handler.Host.ShutdownAsync();
        Assert.False(shutdown.IsCompleted);
        finish.SetException(new COMException("Disconnected", unchecked((int)0x80010108)));
        await shutdown.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, handler.Closed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            handler.Host.LoadAsync(s_document, TestContext.Current.CancellationToken).AsTask());
        Assert.Equal(2, handler.Created);
    }

    [Fact]
    public async Task OnlyInitialNavigationCanPublishTheDocument()
    {
        var view = new WebPreview(new WebPreviewHost());
        var ready = view.WaitForNavigationAsync(TestContext.Current.CancellationToken);
        Assert.True(view.Start(10, "about:blank"));
        Assert.False(view.Start(11, "data:text/html,test"));
        view.Complete(11, false);
        Assert.False(ready.IsCompleted);
        view.Complete(10, true);
        await ready;

        var blocked = new WebPreview(new WebPreviewHost());
        Assert.False(blocked.Start(1, "https://example.invalid/"));
        Assert.False(blocked.Start(2, "about:blank"));
    }

    [Fact]
    public async Task OnlyDetachedControlsReturnTheirSlot()
    {
        var handler = new Handler();
        var host = handler.Host;
        var token = TestContext.Current.CancellationToken;
        var a = await host.LoadAsync(s_document, token);
        var detach = a.Attach();
        var retiring = a.DisposeAsync().AsTask();
        var b = await host.LoadAsync(s_document, token);
        var waiting = host.LoadAsync(s_document, token).AsTask();
        Assert.False(waiting.IsCompleted);
        Assert.Equal(2, handler.Created);
        Assert.Equal(0, handler.Closed);
        detach();
        await retiring.WaitAsync(TimeSpan.FromSeconds(5), token);
        var c = await waiting.WaitAsync(TimeSpan.FromSeconds(5), token);
        await a.DisposeAsync();
        Assert.Equal(1, handler.Closed);
        await b.DisposeAsync();
        await c.DisposeAsync();
        await host.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.Equal(3, handler.Closed);
    }

    [Fact]
    public async Task OversizedDocumentDoesNotCreateAControl()
    {
        var handler = new Handler();
        var document = s_document with { Html = new string('x', 2_000_000) };
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            handler.Host.LoadAsync(document, TestContext.Current.CancellationToken).AsTask());
        Assert.Equal(0, handler.Created);
    }

    private sealed class Handler : IPreviewHandler
    {
        public readonly TaskCompletionSource<WebPreview> First = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Created;
        public int Closed;
        public WebPreviewHost Host { get; }

        public Handler(Func<Task>? initialize = null, Func<WebPreview, CancellationToken, Task>? navigate = null)
        {
            Host = new WebPreviewHost(host =>
            {
                Interlocked.Increment(ref Created);
                return new FakePreview(host, this, initialize, navigate);
            });
        }

        public bool CanHandle(PreviewContext context) => true;

        public ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken) =>
            Host.LoadAsync(s_document with { Context = context }, cancellationToken);
    }

    private sealed class FakePreview(WebPreviewHost host, Handler handler, Func<Task>? initialize,
        Func<WebPreview, CancellationToken, Task>? navigate) : WebPreview(host)
    {
        protected override Task InitializeAsync(PreviewContext context)
        {
            handler.First.TrySetResult(this);
            return initialize?.Invoke() ?? Task.CompletedTask;
        }

        protected override async Task<PreviewSize?> NavigateAsync(WebDocument document, CancellationToken token)
        {
            if (navigate is not null)
            {
                await navigate(this, token);
            }

            return document.Size;
        }

        protected override void Close() => Interlocked.Increment(ref handler.Closed);
    }
}
