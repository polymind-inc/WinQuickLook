using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Web.WebView2.Core;

using WinQuickLook.Components;
using WinQuickLook.Preview;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class PreviewServiceTests
{
    private static readonly string s_file = typeof(PreviewServiceTests).Assembly.Location;

    [Theory]
    [InlineData("finish")]
    [InlineData("reverse")]
    [InlineData("close")]
    [InlineData("fail")]
    public async Task StagedCodeWaitsForItsTitleAndBlocksOpenUntilRevealed(string action)
    {
        var title = new TaskCompletionSource<PreviewSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        var revealing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closes = 0;
        var view = TestCodeView.Create(reveal: _ =>
        {
            revealing.SetResult();
            return finish.Task;
        }, close: () => closes++);
        var calls = 0;
        var service = new PreviewService(new Handler((context, _) => ValueTask.FromResult((++calls) switch
        {
            1 => view.CreateSession(context, "", "", null),
            2 => view.CreateSession(context, "", "", null, "B"),
            _ => Session(context)
        })));
        service.PropertyChanged += (_, _) =>
        {
            if (service.PendingTitle is { } pending)
            {
                title.TrySetResult(pending);
            }
        };

        await service.ShowAsync(s_file);
        var first = service.Session!;
        var loading = service.FollowSelectionAsync(AppContext.BaseDirectory);
        var next = await title.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Null(next.TakePendingCode());
        service.TitleCommitted(first);
        await Assert.ThrowsAsync<TimeoutException>(() =>
            revealing.Task.WaitAsync(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken));
        Assert.Same(first, service.Session);
        Assert.True(service.IsLoading);
        Assert.False(view.CanReuse);
        if (action == "reverse")
        {
            await service.FollowSelectionAsync(s_file);
            service.TitleCommitted(next);
            Assert.False(revealing.Task.IsCompleted);
            Assert.Equal(s_file, service.Session?.Context.Path);
            Assert.Equal(1, closes);
        }
        else
        {
            service.TitleCommitted(next);
            await revealing.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(service.IsLoading);
            Assert.Same(first, service.Session);
            Assert.False(view.CanReuse);
            if (action == "close")
            {
                await service.CloseAsync();
                Assert.Equal(1, closes);
            }

            if (action == "fail")
            {
                finish.SetException(new IOException());
            }
            else
            {
                finish.SetResult();
            }
        }

        await loading;
        Assert.Null(service.PendingTitle);
        Assert.False(service.IsLoading);
        Assert.Equal(action == "finish", view.CanReuse);
        if (action == "finish")
        {
            Assert.Same(next, service.Session);
        }
        else if (action == "fail")
        {
            Assert.Equal(AppContext.BaseDirectory, service.Session?.Context.Path);
            Assert.Null(service.Session?.CodeView);
        }
        else if (action == "close")
        {
            Assert.Null(service.Session);
        }

        await service.CloseAsync();
        Assert.Equal(1, closes);
    }

    [Theory]
    [InlineData("finish")]
    [InlineData("reverse")]
    [InlineData("close")]
    [InlineData("clear")]
    [InlineData("clearAndReselect")]
    [InlineData("clearAndRetry")]
    public async Task InPlaceUpdateRemainsPendingUntilTheBodyIsReady(string action)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = 0;
        var hidden = false;
        var view = TestCodeView.Create((_, _, _) =>
        {
            started.SetResult();
            return finish.Task;
        }, close: () => closed++, hide: () => hidden = true);
        var calls = 0;
        var service = new PreviewService(new Handler((context, _) => ValueTask.FromResult((++calls) switch
        {
            1 => view.CreateSession(context, "", "", null),
            2 => view.CreateSession(context, "", "", null, "B"),
            _ => Session(context)
        })));
        await service.ShowAsync(s_file);
        var first = service.Session;
        service.PropertyChanged += (_, _) =>
        {
            if (service.PendingTitle is { } next)
            {
                service.TitleCommitted(next);
            }
        };
        var detach = action == "close" ? first!.Attach() : null;
        var pending = service.FollowSelectionAsync(AppContext.BaseDirectory);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        if (action == "finish")
        {
            Assert.True(service.IsLoading);
            Assert.Same(first, service.Session);
            finish.SetResult();
            await pending;
            Assert.False(service.IsLoading);
            Assert.Equal(AppContext.BaseDirectory, service.Session?.Context.Path);
            Assert.True(view.CanReuse);
            await service.CloseAsync();
        }
        else
        {
            if (action is "reverse" or "clearAndReselect" or "clearAndRetry")
            {
                if (action != "reverse")
                {
                    await service.FollowSelectionAsync(null);
                    Assert.Null(service.SelectedPath);
                    Assert.Null(service.Session);
                }

                var path = action == "clearAndRetry" ? AppContext.BaseDirectory : s_file;
                var reversal = service.FollowSelectionAsync(path);
                Assert.True(hidden);
                Assert.False(view.CanReuse);
                await reversal;
                Assert.Equal(path, service.Session?.Context.Path);
                Assert.NotSame(first, service.Session);
                Assert.Equal(3, calls);
            }
            else if (action == "clear")
            {
                await service.FollowSelectionAsync(null);
            }
            else
            {
                var closing = service.CloseAsync().AsTask();
                Assert.False(closing.IsCompleted);
                detach!();
                await closing.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }

            Assert.True(hidden);
            Assert.Equal(1, closed);
            var current = service.Session;
            Assert.Equal(action is "close" or "clear", current is null);
            finish.SetResult();
            await pending;
            Assert.Same(current, service.Session);
            Assert.False(service.IsLoading);
            await service.CloseAsync();
        }

        Assert.Equal(1, closed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateScriptCompletionCannotRestoreAClearedSelection(bool fail)
    {
        var script = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hidden = false;
        var view = TestCodeView.Create((_, _, _) =>
        {
            started.SetResult();
            return script.Task;
        }, hide: () => hidden = true);
        var handler = new Handler(async (context, _) =>
        {
            if (context.Path == s_file)
            {
                return view.CreateSession(context, "", "", null);
            }

            if (context.Path == AppContext.BaseDirectory)
            {
                return view.Failed ? Session(context) : view.CreateSession(context, "", "", null, "B");
            }

            loading.SetResult();
            await finish.Task;
            return Session(context);
        });
        var service = new PreviewService(handler);
        await service.ShowAsync(s_file);
        var b = service.FollowSelectionAsync(AppContext.BaseDirectory);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var c = service.FollowSelectionAsync(Path.GetTempPath());
        await loading.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(hidden);
        if (fail)
        {
            script.SetException(new IOException());
        }
        else
        {
            script.SetResult();
        }

        await b;
        Assert.True(service.IsLoading);
        await service.FollowSelectionAsync(null);
        await service.FollowSelectionAsync(AppContext.BaseDirectory);
        finish.SetResult();
        await c;
        Assert.Equal(4, handler.Calls);
        Assert.Equal(AppContext.BaseDirectory, service.Session?.Context.Path);
        Assert.Null(service.Session?.CodeView);
        await service.CloseAsync();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WebProcessFailureBeforePublicationRetriesOnceBeforeFallback(bool returnedSession, bool failAgain)
    {
        var closes = 0;
        var attempts = 0;
        var web = new Handler((context, _) =>
        {
            var navigation = new WebNavigation();
            if (++attempts == 1 || failAgain)
            {
                if (!returnedSession)
                {
                    throw new WebProcessFailedException();
                }

                navigation.ProcessFailed();
            }

            var view = TestCodeView.Create(close: () => closes++, navigation: navigation);
            return ValueTask.FromResult(view.CreateSession(context, "", "", null));
        });
        var fallback = new Handler((context, _) => ValueTask.FromResult(Session(context)));
        var service = new PreviewService(web, fallback);

        await service.ShowAsync(s_file);
        Assert.Equal(2, web.Calls);
        Assert.Equal(failAgain ? 1 : 0, fallback.Calls);
        Assert.Equal(returnedSession ? 1 + fallback.Calls : 0, closes);
        Assert.NotNull(service.Session);
        Assert.Equal(failAgain, service.Session.CodeView is null);
        await service.CloseAsync();
    }

    [Fact]
    public async Task RepeatedIdleFailuresFallBackWithoutAThirdWebView()
    {
        var replacement = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fallback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var web = new Handler((context, _) => ValueTask.FromResult(
            TestCodeView.Create().CreateSession(context, "", "", null)));
        var text = new Handler((context, _) => ValueTask.FromResult(Session(context)));
        var service = new PreviewService(web, text);
        await service.ShowAsync(s_file);
        var first = service.Session!.Navigation!;
        service.PropertyChanged += (_, _) =>
        {
            if (!service.IsLoading)
            {
                (service.Session?.Navigation is null ? fallback : replacement).TrySetResult();
            }
        };

        first.ProcessFailed();
        first.ProcessFailed();
        await replacement.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var second = service.Session!.Navigation!;
        Assert.NotSame(first, second);
        second.ProcessFailed();
        await fallback.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, web.Calls);
        Assert.Equal(1, text.Calls);
        Assert.Equal(s_file, service.Session?.Context.Path);
        await service.CloseAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateProcessFailureCannotReplaceOrReopenAnotherSessionAtTheSamePath(bool close)
    {
        var web = new Handler((context, _) => ValueTask.FromResult(
            TestCodeView.Create().CreateSession(context, "", "", null)));
        var service = new PreviewService(web);
        await service.ShowAsync(s_file);
        var first = service.Session!.Navigation!;
        if (close)
        {
            await service.CloseAsync();
        }
        else
        {
            await service.ShowAsync(s_file);
        }

        var current = service.Session;
        Assert.Null(first.Recover);
        first.ProcessFailed();
        Assert.False(service.IsLoading);
        Assert.Same(current, service.Session);
        await service.CloseAsync();
    }

    [Theory]
    [InlineData(CoreWebView2ProcessFailedKind.BrowserProcessExited, false, true)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessExited, true, true)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive, false, true)]
    [InlineData(CoreWebView2ProcessFailedKind.GpuProcessExited, false, false)]
    [InlineData(CoreWebView2ProcessFailedKind.UtilityProcessExited, true, false)]
    public async Task ReturningToCodeAfterProcessFailureReloadsOnlyInvalidDocuments(
        CoreWebView2ProcessFailedKind kind, bool reverse, bool reload)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var navigation = new WebNavigation();
        var view = TestCodeView.Create((_, _, _) => throw new InvalidOperationException(), navigation: navigation);
        var handler = new Handler(async (context, _) =>
        {
            if (context.IsDirectory)
            {
                started.SetResult();
                await finish.Task;
                return Session(context);
            }

            return navigation.Failed ? Session(context) : view.CreateSession(context, "", "", null);
        });
        var service = new PreviewService(handler);
        await service.ShowAsync(s_file);
        var other = reverse ? service.FollowSelectionAsync(AppContext.BaseDirectory) : Task.CompletedTask;
        if (reverse)
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        Assert.True(view.CanReuse);
        var calls = handler.Calls;
        var reloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.PropertyChanged += (_, _) =>
        {
            if (!service.IsLoading && service.Session?.Context.Path == s_file)
            {
                reloaded.TrySetResult();
            }
        };
        if (WebPreview.InvalidatesDocument(kind))
        {
            navigation.ProcessFailed();
        }

        Assert.Equal(!reload, view.CanReuse);
        if (reverse)
        {
            Assert.Equal(AppContext.BaseDirectory, service.SelectedPath);
            await service.FollowSelectionAsync(s_file);
        }

        if (reload)
        {
            // Idle failures must recover without a selection change.
            await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        finish.SetResult();
        await other;

        await service.FollowSelectionAsync(s_file);
        Assert.Equal(reload ? calls + 1 : calls, handler.Calls);
        Assert.Equal(s_file, service.Session?.Context.Path);
        Assert.Same(reload ? null : view, service.Session?.CodeView);
        await service.CloseAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReselectingAFailedViewRetriesOnlyOnce(bool clearOtherSelection)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = TestCodeView.Create((_, _, _) => Task.FromException(new IOException()));
        var handler = new Handler(async (context, _) =>
        {
            if (context.IsDirectory)
            {
                started.SetResult();
                await finish.Task;
                return Session(context);
            }

            return view.Failed ? Session(context) : view.CreateSession(context, "", "", null);
        });
        var service = new PreviewService(handler);
        await service.ShowAsync(s_file);
        var other = clearOtherSelection ? service.FollowSelectionAsync(AppContext.BaseDirectory) : Task.CompletedTask;
        if (clearOtherSelection)
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        await using var failed = view.CreateSession(service.Session!.Context, "", "", null, "failed");
        await Assert.ThrowsAsync<IOException>(() =>
            view.StageAsync(failed.Context.Name, failed.TakePendingCode()!, TestContext.Current.CancellationToken));
        if (clearOtherSelection)
        {
            await service.FollowSelectionAsync(AppContext.BaseDirectory);
            await service.FollowSelectionAsync(null);
        }

        finish.SetResult();
        await other;
        await service.FollowSelectionAsync(s_file);
        Assert.Equal(clearOtherSelection ? 3 : 2, handler.Calls);
        Assert.Null(service.Session?.CodeView);
        await service.CloseAsync();
    }

    [Fact]
    public async Task ReversalBeforePublicationDoesNotWriteThePendingDocument()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var updates = 0;
        var closed = 0;
        var view = TestCodeView.Create((_, _, _) =>
        {
            updates++;
            return Task.CompletedTask;
        }, close: () => closed++);
        var service = new PreviewService(new Handler(async (context, _) =>
        {
            if (!context.IsDirectory)
            {
                return view.CreateSession(context, "", "", null);
            }

            var next = view.CreateSession(context, "", "", null, "pending");
            started.SetResult();
            await finish.Task;
            return next;
        }));

        await service.ShowAsync(s_file);
        var first = service.Session;
        var pending = service.FollowSelectionAsync(AppContext.BaseDirectory);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await service.FollowSelectionAsync(s_file);
        finish.SetResult();
        await pending;
        Assert.Same(first, service.Session);
        Assert.Equal(0, updates);
        Assert.Equal(0, closed);
        await service.CloseAsync();
        Assert.Equal(1, closed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedUpdateRetriesOnlyIfItsSessionIsStillCurrent(bool reopen)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closes = 0;
        var view = TestCodeView.Create((_, _, _) =>
        {
            started.SetResult();
            return finish.Task;
        }, close: () => closes++);
        var calls = 0;
        var service = new PreviewService(new Handler((context, _) => ValueTask.FromResult((++calls) switch
        {
            1 => view.CreateSession(context, "", "", null),
            2 => view.CreateSession(context, "", "", null, "new"),
            _ => Session(context)
        })));

        await service.ShowAsync(s_file);
        var update = service.ShowAsync(s_file);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        if (reopen)
        {
            await service.CloseAsync();
            await service.ShowAsync(s_file);
        }

        finish.SetException(new IOException());
        await update;
        Assert.Equal(3, calls);
        Assert.Equal(1, closes);
        Assert.Equal(s_file, service.Session?.Context.Path);
        Assert.Null(service.Session?.CodeView);
        await service.CloseAsync();
    }

    [Fact]
    public async Task StartsOnlyTheVisibleSessionOnceEvenWhenAPathIsReopened()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var plays = 0;
        var releases = 0;
        var service = new PreviewService(new Handler(async (context, _) =>
        {
            if (context.IsDirectory)
            {
                started.SetResult();
                await finish.Task;
            }

            return new PreviewSession(context, () => throw new NotSupportedException(), () =>
            {
                releases++;
                return ValueTask.CompletedTask;
            })
            {
                StartPlayback = () => plays++
            };
        }));

        await service.ShowAsync(s_file);
        var first = service.CreateDisplayCallback(() => true, () => s_file);
        var pending = service.FollowSelectionAsync(AppContext.BaseDirectory);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        first();
        await service.ShowAsync(s_file);
        finish.SetResult();
        await pending;
        first();
        Assert.Equal(0, plays);
        Assert.Equal(2, releases);

        var current = service.CreateDisplayCallback(() => true, () => s_file);
        current();
        current();
        Assert.Equal(1, plays);
        await service.CloseAsync();
        current();
        Assert.Equal(1, plays);
        Assert.Equal(3, releases);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task RestoresOnlyInterruptedPlaybackWhenReusingSession(bool playing, bool returnToMedia)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumeCount = 0;
        var service = new PreviewService(new Handler(async (context, _) =>
        {
            if (context.IsDirectory)
            {
                started.TrySetResult();
                await finish.Task;
                return Session(context);
            }

            return new PreviewSession(context, () => throw new NotSupportedException())
            {
                StartPlayback = () => playing = true,
                SuspendPlayback = () =>
                {
                    if (!playing)
                    {
                        return null;
                    }

                    playing = false;
                    return () =>
                    {
                        resumeCount++;
                        playing = true;
                    };
                }
            };
        }));

        await service.ShowAsync(s_file);
        var manuallyPaused = !playing;
        service.CreateDisplayCallback(() => true, () => s_file)();
        playing = !manuallyPaused;
        var shouldResume = playing && returnToMedia;
        var pending = service.FollowSelectionAsync(AppContext.BaseDirectory);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(playing);
        if (returnToMedia)
        {
            var another = service.FollowSelectionAsync(Path.GetTempPath());
            await service.FollowSelectionAsync(s_file);
            await service.FollowSelectionAsync(s_file);
            finish.SetResult();
            await another;
        }
        else
        {
            finish.SetResult();
        }

        await pending;
        service.CreateDisplayCallback(() => true, () => service.SelectedPath)();
        Assert.Equal(shouldResume, playing);
        Assert.Equal(shouldResume ? 1 : 0, resumeCount);
        await service.CloseAsync();
    }

    [Fact]
    public async Task ClearingSelectionWhileLoadingDiscardsTheRetainedSessionsQueuedStart()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var plays = 0;
        var service = new PreviewService(new Handler(async (context, _) =>
        {
            if (context.IsDirectory)
            {
                started.SetResult();
                await finish.Task;
            }
            return new PreviewSession(context, () => throw new NotSupportedException()) { StartPlayback = () => plays++ };
        }));

        await service.ShowAsync(s_file);
        var first = service.CreateDisplayCallback(() => true, () => s_file);
        var pending = service.FollowSelectionAsync(AppContext.BaseDirectory);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await service.FollowSelectionAsync(null);
        first();
        service.CreateDisplayCallback(() => true, () => s_file)();
        finish.SetResult();
        await pending;
        Assert.Equal(0, plays);
        await service.CloseAsync();
    }

    [Fact]
    public async Task ReopeningTheSamePathInvalidatesQueuedSlowAndReadyReveals()
    {
        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new PreviewService(new Handler(async (context, _) =>
        {
            await finish.Task;
            return Session(context);
        }));
        service.PropertyChanged += (_, _) => loading.TrySetResult();
        var reveals = 0;
        Action QueueReveal() => service.CreateDisplayCallback(() => { reveals++; return true; }, () => s_file);
        var pending = service.ShowAsync(s_file);
        await loading.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Null(service.Session);
        Assert.True(service.IsSlowLoading);
        var slow = QueueReveal();
        finish.SetResult();
        await pending;
        slow();
        Assert.Equal(0, reveals);
        var ready = QueueReveal();
        await service.CloseAsync();
        finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reopened = service.ShowAsync(s_file);
        Assert.False(service.IsSlowLoading);
        slow();
        ready();
        Assert.Equal(0, reveals);
        finish.SetResult();
        await reopened;
        QueueReveal()();
        Assert.Equal(1, reveals);
        await service.CloseAsync();
    }

    [Fact]
    public async Task SlowMediaChecksTheSourceEvenAfterThePreviewTakesFocus()
    {
        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var plays = 0;
        var service = new PreviewService(new Handler(async (context, _) =>
        {
            await finish.Task;
            return new PreviewSession(context, () => throw new NotSupportedException()) { StartPlayback = () => plays++ };
        }));

        var previewFocused = false;
        var queries = 0;
        Action? display = null;
        service.PropertyChanged += (_, _) =>
        {
            display = service.CreateDisplayCallback(() => true, () =>
            {
                Assert.True(previewFocused);
                queries++;
                return s_file;
            });
            loading.TrySetResult();
        };

        var pending = service.ShowAsync(s_file);
        await loading.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        display!();
        Assert.Equal(0, queries);
        previewFocused = true;
        finish.SetResult();
        await pending;
        display();
        display();
        Assert.Equal(1, queries);
        Assert.Equal(1, plays);
        await service.CloseAsync();
    }

    [Fact]
    public async Task ChecksLiveSelectionBeforeDebouncedRefreshAndRetriesWhenItSettles()
    {
        var plays = 0;
        var service = new PreviewService(new Handler((context, _) => ValueTask.FromResult(
            new PreviewSession(context, () => throw new NotSupportedException()) { StartPlayback = () => plays++ })));
        string? live = AppContext.BaseDirectory;
        Action? queued = null;
        service.PropertyChanged += (_, _) => queued = service.CreateDisplayCallback(() => true, () => live);
        await service.ShowAsync(s_file);
        queued!();
        Assert.Equal(0, plays);
        var skipped = queued;
        live = s_file;
        await service.FollowSelectionAsync(live);
        Assert.NotSame(skipped, queued);
        queued();
        Assert.Equal(1, plays);
        await service.CloseAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelsPendingSelectionWithoutReloading(bool deselect)
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = 0;
        var handler = new Handler(async (context, token) =>
        {
            if (context.IsDirectory)
            {
                started.SetResult(token);
                await finish.Task;
            }

            return Session(context, () => released++);
        });
        var service = new PreviewService(handler);
        await service.ShowAsync(s_file);
        var visible = Assert.IsType<PreviewSession>(service.Session);

        var pending = service.FollowSelectionAsync(AppContext.BaseDirectory);
        var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await service.FollowSelectionAsync(deselect ? null : s_file);
        await service.FollowSelectionAsync(s_file);
        Assert.True(token.IsCancellationRequested);
        Assert.False(service.IsLoading);
        Assert.Equal(s_file, service.SelectedPath);
        Assert.Equal(0, released);

        finish.SetResult();
        await pending;
        Assert.Same(visible, service.Session);
        Assert.Equal(2, handler.Calls);
        Assert.Equal(1, released);
        await service.CloseAsync();
        Assert.Equal(2, released);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeepsPreviousSessionUntilReplacementIsReady(bool fail)
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposed = 0;
        var service = new PreviewService(new Handler(async (context, _) =>
        {
            if (!context.IsDirectory)
            {
                return Session(context, () => disposed++);
            }

            await finish.Task;
            return fail ? throw new IOException() : Session(context);
        }));

        await service.ShowAsync(s_file);
        var previous = Assert.IsType<PreviewSession>(service.Session);
        var emptyFrames = 0;
        service.PropertyChanged += (_, _) =>
        {
            if (service.IsLoading)
            {
                loading.TrySetResult();
            }

            if (service.SelectedPath is not null && service.Session is null && !service.Failed)
            {
                emptyFrames++;
            }
        };

        var replacement = service.ShowAsync(AppContext.BaseDirectory);
        Assert.True(service.IsLoading);
        Assert.False(service.IsSlowLoading);
        await loading.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(service.IsSlowLoading);
        Assert.Equal(AppContext.BaseDirectory, service.SelectedPath);
        Assert.Same(previous, service.Session);
        Assert.Equal(0, disposed);

        finish.SetResult();
        await replacement;
        Assert.Equal(0, emptyFrames);
        Assert.Equal(1, disposed);
        Assert.False(service.IsLoading);
        Assert.False(service.IsSlowLoading);
        Assert.Equal(fail, service.Failed);
        Assert.Equal(!fail, service.Session?.Context.IsDirectory == true);
        await service.CloseAsync();
    }

    [Fact]
    public async Task ClosingDuringReplacementReleasesBothSessionsWithoutReopening()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposed = 0;
        var service = new PreviewService(new Handler(async (context, _) =>
        {
            if (context.IsDirectory)
            {
                started.SetResult();
                await finish.Task;
            }

            return Session(context, () => disposed++);
        }));

        await service.ShowAsync(s_file);
        var replacement = service.ShowAsync(AppContext.BaseDirectory);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await service.CloseAsync();
        Assert.Equal(1, disposed);
        finish.SetResult();
        await replacement;
        Assert.Equal(2, disposed);
        Assert.Null(service.Session);
        Assert.Null(service.SelectedPath);
        Assert.False(service.IsLoading);
    }

    [Fact]
    public async Task UsesFirstSuccessfulHandlerInRegistrationOrder()
    {
        var skipped = new Handler((_, _) => throw new InvalidOperationException(), false);
        var broken = new Handler((_, _) => throw new IOException());
        var fallback = new Handler((context, _) => ValueTask.FromResult(Session(context)));
        var unused = new Handler((_, _) => throw new InvalidOperationException());
        var service = new PreviewService(skipped, broken, fallback, unused);

        await service.ShowAsync(s_file);

        Assert.Equal(0, skipped.Calls);
        Assert.Equal(1, broken.Calls);
        Assert.Equal(1, fallback.Calls);
        Assert.Equal(0, unused.Calls);
        Assert.Equal(new FileInfo(s_file).Length, service.Session?.Context.Size);
        Assert.False(service.Failed);
        await service.CloseAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateCompletionCannotReplaceOrResurrectPreview(bool reopen)
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposed = 0;
        var handler = new Handler(async (context, token) =>
        {
            if (started.TrySetResult(token))
            {
                await finish.Task;
                return Session(context, () => disposed++);
            }

            return Session(context);
        });
        var service = new PreviewService(handler);

        var first = service.ShowAsync(s_file);
        var cancellation = await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        if (reopen)
        {
            // The same path can be selected twice. Comparing paths would accept the stale result.
            await service.ShowAsync(s_file);
        }
        else
        {
            await service.CloseAsync();
        }

        var expected = service.Session;
        Assert.True(cancellation.IsCancellationRequested);
        Assert.Equal(reopen, expected is not null);
        finish.SetResult();
        await first;

        Assert.Same(expected, service.Session);
        Assert.False(service.Failed);
        Assert.Equal(1, disposed);
        await service.CloseAsync();
    }

    [Fact]
    public async Task ThrowingCancellationCallbackCannotBlockNewSelection()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = false;
        var released = 0;
        var service = new PreviewService(new Handler(async (context, token) =>
        {
            if (context.IsDirectory)
            {
                return Session(context);
            }

            using var registration = token.Register(() =>
            {
                cancelled = true;
                throw new InvalidOperationException();
            });
            started.SetResult();
            await finish.Task;
            return Session(context, () => released++);
        }));

        var pending = service.ShowAsync(s_file);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await service.FollowSelectionAsync(AppContext.BaseDirectory);
        Assert.True(cancelled);
        var current = Assert.IsType<PreviewSession>(service.Session);
        Assert.True(current.Context.IsDirectory);

        finish.SetResult();
        await pending;
        Assert.Same(current, service.Session);
        Assert.Equal(1, released);
        await service.CloseAsync();
    }

    [Fact]
    public async Task CleanupFailureDoesNotPreventReplacementOrClose()
    {
        var attempts = 0;
        var service = new PreviewService(new Handler((context, _) =>
            ValueTask.FromResult(Session(context, () =>
            {
                attempts++;
                throw new IOException();
            }))));

        await service.ShowAsync(s_file);
        await service.ShowAsync(AppContext.BaseDirectory);
        Assert.True(service.Session?.Context.IsDirectory);
        Assert.False(service.Failed);
        await service.CloseAsync();
        await service.CloseAsync();
        Assert.Null(service.Session);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task OnlyCommittedSessionsWaitForDetachmentWhenUpdatesCoalesce()
    {
        var filesReleased = 0;
        var directoriesReleased = 0;
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new PreviewService(new Handler((context, _) =>
            ValueTask.FromResult(Session(context, context.IsDirectory ? () => directoriesReleased++ : () => filesReleased++))));

        await service.ShowAsync(s_file);
        var first = Assert.IsType<PreviewSession>(service.Session);
        var detach = first.Attach();
        service.PropertyChanged += (_, _) =>
        {
            if (service.Session?.Context.IsDirectory == true)
            {
                published.TrySetResult();
            }
        };

        var replacement = service.ShowAsync(AppContext.BaseDirectory);
        await published.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        // The intermediate directory never reaches the UI before the same file reopens.
        await service.ShowAsync(s_file).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(1, directoriesReleased);
        Assert.Equal(0, filesReleased);
        Assert.False(replacement.IsCompleted);
        var reopened = Assert.IsType<PreviewSession>(service.Session);
        Assert.NotEqual(first.RenderKey, reopened.RenderKey);
        var detachReopened = reopened.Attach();
        detach();
        await replacement.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(1, filesReleased);

        var closing = service.CloseAsync().AsTask();
        Assert.False(closing.IsCompleted);
        Assert.Null(service.Session);
        detachReopened();
        await closing.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await service.CloseAsync();
        Assert.Equal(2, filesReleased);
        Assert.Equal(1, directoriesReleased);
    }

    [Fact]
    public async Task ReleasesSessionOnceOnReplacementAndClose()
    {
        var disposed = 0;
        var service = new PreviewService(new Handler((context, _) =>
            ValueTask.FromResult(Session(context, () => disposed++))));

        await service.ShowAsync(s_file);
        var previous = Assert.IsType<PreviewSession>(service.Session);
        await service.ShowAsync(AppContext.BaseDirectory);
        Assert.True(service.Session?.Context.IsDirectory);
        await previous.DisposeAsync();
        Assert.Equal(1, disposed);

        await service.CloseAsync();
        await service.CloseAsync();
        Assert.Equal(2, disposed);
        Assert.Null(service.Session);
        Assert.Null(service.SelectedPath);
    }

    [Fact]
    public async Task FailureClearsOnNextSelection()
    {
        var service = new PreviewService(new Handler((context, _) => context.IsDirectory
            ? ValueTask.FromResult(Session(context))
            : throw new IOException()));

        await service.ShowAsync(s_file);
        Assert.True(service.Failed);
        Assert.Null(service.Session);

        await service.ShowAsync(AppContext.BaseDirectory);
        Assert.False(service.Failed);
        Assert.NotNull(service.Session);
        await service.CloseAsync();
    }

    private static PreviewSession Session(PreviewContext context, Action? release = null) =>
        new(context, () => throw new NotSupportedException(), () =>
        {
            release?.Invoke();
            return ValueTask.CompletedTask;
        });

    private sealed class Handler(Func<PreviewContext, CancellationToken, ValueTask<PreviewSession>> create,
        bool accepts = true) : IPreviewHandler
    {
        public int Calls { get; private set; }

        public bool CanHandle(PreviewContext context) => accepts;

        public ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken)
        {
            Calls++;
            return create(context, cancellationToken);
        }
    }
}
