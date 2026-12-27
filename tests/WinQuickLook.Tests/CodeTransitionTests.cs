using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Web.WebView2.Core;

using WinQuickLook.Components;
using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class CodeTransitionTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("WinQuickLook-Code-");
    private readonly List<View> _views = [];
    private readonly TaskCompletionSource _paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string? _pause;
    private bool _observeCancellation;
    private WebPreviewHost _host = null!;

    public void Dispose() => _directory.Delete(recursive: true);

    private string Sample(string name)
    {
        var path = Path.Combine(_directory.FullName, name);
        File.WriteAllText(path, $"// {name}");
        return path;
    }

    private PreviewService CreateService()
    {
        _host = new WebPreviewHost(host =>
        {
            var view = new View(host, this);
            _views.Add(view);
            return view;
        });
        var service = new PreviewService(new DocumentPreviewHandler(_host));
        service.PropertyChanged += (_, _) =>
        {
            if (service.PendingTitle is { } title)
            {
                if (_pause == "title")
                {
                    _paused.TrySetResult();
                }
                else
                {
                    service.TitleCommitted(title);
                }
            }
        };
        return service;
    }

    private Task PauseAsync(string step, CancellationToken token)
    {
        if (_pause != step)
        {
            return Task.CompletedTask;
        }

        _paused.TrySetResult();
        // A dispatched script can finish after cancellation.
        return _observeCancellation ? _finish.Task.WaitAsync(token) : _finish.Task;
    }

    private sealed class View(WebPreviewHost host, CodeTransitionTests test) : WebPreview(host)
    {
        public int Closed;
        public int Hidden;
        public int Revealed;

        protected override Task InitializeAsync(PreviewContext context) => Task.CompletedTask;
        protected override Task<PreviewSize?> NavigateAsync(WebDocument document, CancellationToken token) =>
            Task.FromResult(document.Size);

        internal override Task StageCodeAsync(string name, string html, CancellationToken token) => test.PauseAsync("stage", token);

        internal override Task ApplyCodeAsync(CancellationToken token) => test.PauseAsync("apply", token);

        internal override void RevealCode() => Revealed++;
        internal override void HideCode() => Hidden++;
        protected override void Close() => Interlocked.Increment(ref Closed);
    }

    [Theory]
    [InlineData("a.cs", "b.md")]
    [InlineData("a.cs", "b.html")]
    [InlineData("a.md", "b.cs")]
    [InlineData("a.html", "b.cs")]
    public async Task FreshViewUnlessBothFilesAreGeneratedSource(string first, string second)
    {
        var service = CreateService();
        await service.ShowAsync(Sample(first));
        var old = Assert.IsType<PreviewSession>(service.Session);
        var detach = old.Attach();
        service.PropertyChanged += (_, _) =>
        {
            if (service.Session != old)
            {
                detach();
            }
        };
        await service.ShowAsync(Sample(second)).WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.NotEqual(old.VisualKey, service.Session?.VisualKey);
        Assert.Equal(2, _views.Count);
        await service.CloseAsync();
        Assert.All(_views, view => Assert.Equal(1, view.Closed));
    }

    [Fact]
    public async Task ReusesAnAttachedCodeViewAcrossLanguagesByDefault()
    {
        var service = CreateService();
        await service.ShowAsync(Sample("a.cs"));
        var old = Assert.IsType<PreviewSession>(service.Session);
        var detach = old.Attach();
        await service.ShowAsync(Sample("b.py")).WaitAsync(TimeSpan.FromSeconds(5), Token);
        var next = Assert.IsType<PreviewSession>(service.Session);
        Assert.Equal("b.py", next.Context.Name);
        Assert.NotEqual(old.Detail, next.Detail);
        Assert.Equal(old.VisualKey, next.VisualKey);
        Assert.Equal(1, Assert.Single(_views).Revealed);
        detach();
        await service.CloseAsync();
        Assert.Equal(1, _views[0].Closed);
    }

    [Fact]
    public async Task RecreatesOnlyAfterTwentyFourSuccessfulDisplays()
    {
        var service = CreateService();
        Action? detach = null;
        string? key = null;
        service.PropertyChanged += (_, _) =>
        {
            if (service.Session is { } session && key != session.VisualKey)
            {
                detach?.Invoke();
                key = session.VisualKey;
                detach = session.Attach();
            }
        };

        for (var i = 0; i < 49; i++)
        {
            var path = Sample($"{i}.cs");
            await service.ShowAsync(path).WaitAsync(TimeSpan.FromSeconds(5), Token);
            var session = Assert.IsType<PreviewSession>(service.Session);
            Assert.Equal(path, session.Context.Path);
            Assert.Null(session.Transition);
            Assert.Null(service.PendingTitle);
            Assert.Equal(i / 24 + 1, _views.Count);
            Assert.Equal(i % 24, _views[^1].Revealed);
            Assert.True(session.IsAttached);
        }

        var closing = service.CloseAsync();
        Assert.False(closing.IsCompleted);
        detach!();
        await closing;
        await _host.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.All(_views, view => Assert.Equal(1, view.Closed));
    }

    [Theory]
    [InlineData("stage", "reverse")]
    [InlineData("stage", "deselect")]
    [InlineData("stage", "close")]
    [InlineData("stage", "shutdown")]
    [InlineData("title", "reverse")]
    [InlineData("title", "deselect")]
    [InlineData("title", "close")]
    [InlineData("title", "shutdown")]
    [InlineData("apply", "reverse")]
    [InlineData("apply", "deselect")]
    [InlineData("apply", "close")]
    [InlineData("apply", "shutdown")]
    public async Task RetiredViewCannotPublishLate(string step, string action)
    {
        _pause = step;
        var service = CreateService();
        var a = Sample("a.cs");
        var b = Sample("b.cs");
        await service.ShowAsync(a);
        var old = Assert.IsType<PreviewSession>(service.Session);
        var detach = old.Attach();
        var pending = service.FollowSelectionAsync(b);
        await _paused.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.True(service.IsLoading);
        Assert.False(service.CanOpen(old));
        Assert.Same(old, service.Session);
        var title = service.PendingTitle;
        Assert.Equal(step == "stage" ? null : b, title?.Context.Path);
        var closing = Task.CompletedTask;
        if (action is "close" or "shutdown")
        {
            closing = service.CloseAsync().AsTask();
            if (action == "shutdown")
            {
                closing = Task.WhenAll(closing, _host.ShutdownAsync());
            }

            Assert.False(closing.IsCompleted);
        }
        else if (action == "reverse")
        {
            await service.FollowSelectionAsync(a);
        }
        else
        {
            await service.FollowSelectionAsync(null);
            Assert.Null(service.Session);
            Assert.Null(service.SelectedPath);
            await service.FollowSelectionAsync(b);
        }

        var current = service.Session;
        Assert.Null(service.PendingTitle);
        Assert.False(service.IsLoading);
        Assert.Equal(action switch { "reverse" => a, "deselect" => b, _ => null }, current?.Context.Path);
        Assert.NotEqual(old.VisualKey, current?.VisualKey);
        Assert.Equal(1, _views[0].Hidden);
        Assert.Equal(0, _views[0].Closed);
        detach();
        await closing.WaitAsync(TimeSpan.FromSeconds(5), Token);
        if (title is not null)
        {
            service.TitleCommitted(title);
        }

        _finish.SetResult();
        await pending.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Same(current, service.Session);
        Assert.Equal(0, _views[0].Revealed);
        await service.CloseAsync();
        await _host.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.All(_views, view => Assert.Equal(1, view.Closed));
    }

    [Fact]
    public async Task SuccessfulUpdateMovesCommandsAndRecoveryToTheNewFile()
    {
        var service = CreateService();
        await service.ShowAsync(Sample("a.cs"));
        var old = Assert.IsType<PreviewSession>(service.Session);
        var detach = old.Attach();
        Assert.True(service.CanOpen(old));
        var path = Sample("b.cs");
        await service.ShowAsync(path);
        var current = Assert.IsType<PreviewSession>(service.Session);
        Assert.Equal(old.VisualKey, current.VisualKey);
        Assert.False(service.CanOpen(old));
        Assert.True(service.CanOpen(current));
        old.Invalidate();
        Assert.Same(current, service.Session);

        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.PropertyChanged += (_, _) =>
        {
            if (!service.IsLoading)
            {
                recovered.TrySetResult();
            }
        };
        _views[0].ProcessFailed(CoreWebView2ProcessFailedKind.RenderProcessExited);
        Assert.True(current.IsInvalidated);
        Assert.False(service.CanOpen(current));
        detach();
        await recovered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        var next = Assert.IsType<PreviewSession>(service.Session);
        Assert.Equal(path, next.Context.Path);
        Assert.NotEqual(current.VisualKey, next.VisualKey);
        Assert.True(service.CanOpen(next));
        await service.CloseAsync();
        await _host.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal(2, _views.Count);
        Assert.All(_views, view => Assert.Equal(1, view.Closed));
    }

    [Theory]
    [InlineData("stage")]
    [InlineData("apply")]
    public async Task FailedScriptNeverRevealsOrRetriesTheSameView(string step)
    {
        _pause = step;
        var service = CreateService();
        await service.ShowAsync(Sample("a.cs"));
        var detach = service.Session!.Attach();
        var path = Sample("b.cs");
        var pending = service.FollowSelectionAsync(path);
        await _paused.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        _finish.SetException(new InvalidDataException());
        await pending.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal(path, service.Session?.Context.Path);
        Assert.Null(service.PendingTitle);
        Assert.Equal(2, _views.Count);
        Assert.Equal(1, _views[0].Hidden);
        Assert.Equal(0, _views[0].Revealed);
        detach();
        await service.CloseAsync();
        await _host.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.All(_views, view => Assert.Equal(1, view.Closed));
    }

    [Theory]
    [InlineData("stage", true)]
    [InlineData("stage", false)]
    [InlineData("title", true)]
    [InlineData("apply", true)]
    [InlineData("apply", false)]
    public async Task ProcessLossRetiresTheVisualAndConsumesOneRetry(string step, bool observeCancellation)
    {
        _pause = step;
        _observeCancellation = observeCancellation;
        var service = CreateService();
        await service.ShowAsync(Sample("a.cs"));
        var detach = service.Session!.Attach();
        var path = Sample("b.cs");
        var pending = service.ShowAsync(path);
        await _paused.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        _views[0].ProcessFailed(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive);
        detach();
        if (!observeCancellation)
        {
            _finish.SetResult();
        }

        // A cancellable wait must recover without a response from the dead renderer.
        await pending.WaitAsync(TimeSpan.FromSeconds(5), Token);
        _finish.TrySetResult();
        Assert.Equal(path, service.Session?.Context.Path);
        Assert.Equal(2, _views.Count);
        Assert.Equal(0, _views[0].Revealed);
        _views[1].ProcessFailed(CoreWebView2ProcessFailedKind.BrowserProcessExited);
        Assert.True(service.Failed);
        Assert.Null(service.Session);
        await _host.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal(2, _views.Count);
        Assert.All(_views, view => Assert.Equal(1, view.Closed));
    }
}
