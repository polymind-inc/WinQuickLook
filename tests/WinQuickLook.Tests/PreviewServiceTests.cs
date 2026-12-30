using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using WinQuickLook.Preview;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class PreviewServiceTests
{
    private static readonly string s_file = typeof(PreviewServiceTests).Assembly.Location;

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
        var first = service.CreateDisplayCallback(() => true, play => play(s_file));
        var pending = service.FollowSelectionAsync(AppContext.BaseDirectory);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        first();
        await service.ShowAsync(s_file);
        finish.SetResult();
        await pending;
        first();
        Assert.Equal(0, plays);
        Assert.Equal(2, releases);

        var current = service.CreateDisplayCallback(() => true, play => play(s_file));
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
        service.CreateDisplayCallback(() => true, play => play(s_file))();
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
        service.CreateDisplayCallback(() => true, play => play(service.SelectedPath))();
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
        var first = service.CreateDisplayCallback(() => true, play => play(s_file));
        var pending = service.FollowSelectionAsync(AppContext.BaseDirectory);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await service.FollowSelectionAsync(null);
        first();
        service.CreateDisplayCallback(() => true, play => play(s_file))();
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
        Action QueueReveal() => service.CreateDisplayCallback(() => { reveals++; return true; }, play => play(s_file));
        var pending = service.ShowAsync(s_file);
        await loading.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Null(service.Session);
        var slow = QueueReveal();
        finish.SetResult();
        await pending;
        slow();
        Assert.Equal(0, reveals);
        var ready = QueueReveal();
        await service.CloseAsync();
        finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reopened = service.ShowAsync(s_file);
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
            display = service.CreateDisplayCallback(() => true, play =>
            {
                Assert.True(previewFocused);
                queries++;
                play(s_file);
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
    public async Task ManualPlaybackChangeCancelsTheOutstandingAutoStart()
    {
        var plays = 0;
        var service = new PreviewService(new Handler((context, _) => ValueTask.FromResult(
            new PreviewSession(context, () => throw new NotSupportedException()) { StartPlayback = () => plays++ })));
        await service.ShowAsync(s_file);
        Action<string?>? complete = null;
        service.CreateDisplayCallback(() => true, play => complete = play)();
        service.Session!.CancelAutoPlay();
        complete!(s_file);
        await service.FollowSelectionAsync(s_file);
        service.CreateDisplayCallback(() => true, play => play(s_file))();
        Assert.Equal(0, plays);
        await service.CloseAsync();
    }

    [Fact]
    public async Task LatePlaybackCheckCannotStartAReopenedPath()
    {
        var plays = 0;
        var service = new PreviewService(new Handler((context, _) => ValueTask.FromResult(
            new PreviewSession(context, () => throw new NotSupportedException()) { StartPlayback = () => plays++ })));
        await service.ShowAsync(s_file);
        Action<string?>? previous = null;
        service.CreateDisplayCallback(() => true, play => previous = play)();
        await service.CloseAsync();
        await service.ShowAsync(s_file);
        previous!(s_file);
        Assert.Equal(0, plays);

        Action<string?>? current = null;
        service.CreateDisplayCallback(() => true, play => current = play)();
        current!(s_file);
        current(s_file);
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
        service.PropertyChanged += (_, _) => queued = service.CreateDisplayCallback(() => true, play => play(live));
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
        await loading.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(AppContext.BaseDirectory, service.SelectedPath);
        Assert.Same(previous, service.Session);
        Assert.Equal(0, disposed);

        finish.SetResult();
        await replacement;
        Assert.Equal(0, emptyFrames);
        Assert.Equal(1, disposed);
        Assert.False(service.IsLoading);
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidatedCandidateAndVisibleSessionShareOneReplacement(bool beforePublication)
    {
        var attempts = 0;
        var releases = 0;
        var handler = new Handler((context, _) =>
        {
            var candidate = Session(context, () => Interlocked.Increment(ref releases));
            if (++attempts == 1 && beforePublication)
            {
                candidate.Invalidate();
            }

            return ValueTask.FromResult(candidate);
        });
        var fallback = new Handler((context, _) => ValueTask.FromResult(Session(context)));
        var service = new PreviewService(handler, fallback);
        await service.ShowAsync(s_file);
        if (!beforePublication)
        {
            await InvalidateAndWaitAsync(service);
        }

        await service.FollowSelectionAsync(s_file);
        await InvalidateAndWaitAsync(service);
        Assert.Equal(2, handler.Calls);
        Assert.Equal(1, fallback.Calls);
        Assert.Equal(2, releases);
        Assert.False(service.Failed);
        await service.CloseAsync();
    }

    [Fact]
    public async Task RecoveryReadsTheCurrentFileAndReleasesItWhenDeleted()
    {
        var file = Path.GetTempFileName();
        try
        {
            var released = 0;
            var service = new PreviewService(new Handler((context, _) =>
                ValueTask.FromResult(Session(context, () => Interlocked.Increment(ref released)))));
            await service.ShowAsync(file);
            File.WriteAllBytes(file, [1, 2, 3]);
            await InvalidateAndWaitAsync(service);
            Assert.Equal(3, service.Session?.Context.Size);

            File.Delete(file);
            await InvalidateAndWaitAsync(service);
            Assert.True(service.Failed);
            Assert.Null(service.Session);
            Assert.Equal(2, released);
            await service.CloseAsync();
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static async Task InvalidateAndWaitAsync(PreviewService service)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, EventArgs args)
        {
            if (!service.IsLoading)
            {
                finished.TrySetResult();
            }
        }

        var session = Assert.IsType<PreviewSession>(service.Session);
        service.PropertyChanged += Changed;
        session.Invalidate();
        session.Invalidate();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        service.PropertyChanged -= Changed;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeselectingDuringReplacementCannotRestoreInvalidSession(bool otherSelection)
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var discarded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releases = 0;
        var calls = 0;
        var service = new PreviewService(new Handler(async (context, token) =>
        {
            if (++calls == 2)
            {
                started.SetResult(token);
                await finish.Task;
                return Session(context, discarded.SetResult);
            }

            return Session(context, () => releases++);
        }));

        await service.ShowAsync(s_file);
        var old = Assert.IsType<PreviewSession>(service.Session);
        if (otherSelection)
        {
            _ = service.FollowSelectionAsync(AppContext.BaseDirectory);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        old.Invalidate();
        var pending = await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Null(service.Session);
        Assert.Equal(1, releases);
        await service.FollowSelectionAsync(null);
        Assert.True(pending.IsCancellationRequested);
        Assert.Null(service.SelectedPath);
        Assert.Null(service.Session);
        Assert.False(service.IsLoading);
        Assert.False(service.Failed);

        await service.FollowSelectionAsync(s_file);
        var current = Assert.IsType<PreviewSession>(service.Session);
        finish.SetResult();
        await discarded.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Same(current, service.Session);
        Assert.NotSame(old, current);
        Assert.Equal(3, calls);
        await service.CloseAsync();
        Assert.Equal(2, releases);
    }

    [Fact]
    public async Task InvalidationAfterDeselectionDoesNotRestartTheLoad()
    {
        var handler = new Handler((context, _) => ValueTask.FromResult(Session(context)));
        var service = new PreviewService(handler);
        await service.ShowAsync(s_file);
        await service.FollowSelectionAsync(null);
        var old = Assert.IsType<PreviewSession>(service.Session);
        old.Invalidate();
        Assert.Null(service.Session);
        Assert.Null(service.SelectedPath);
        Assert.False(service.IsLoading);
        Assert.Equal(1, handler.Calls);
        await service.FollowSelectionAsync(s_file);
        Assert.NotNull(service.Session);
        await service.CloseAsync();
    }

    [Fact]
    public async Task LateInvalidationCannotReplaceReopenedPath()
    {
        var handler = new Handler((context, _) => ValueTask.FromResult(Session(context)));
        var service = new PreviewService(handler);
        await service.ShowAsync(s_file);
        var stale = Assert.IsType<PreviewSession>(service.Session);
        await service.CloseAsync();
        await service.ShowAsync(s_file);
        var current = service.Session;
        stale.Invalidate();
        Assert.False(service.IsLoading);
        Assert.Same(current, service.Session);
        await service.CloseAsync();
    }

    [Fact]
    public async Task LateFolderUpdatesCannotRefreshAReplacementOrReopenedSession()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new PreviewService(new Handler(async (context, _) =>
        {
            if (!context.IsDirectory)
            {
                started.SetResult();
                await finish.Task;
            }

            return Session(context);
        }));
        await service.ShowAsync(AppContext.BaseDirectory);
        var first = Assert.IsType<PreviewSession>(service.Session);
        var notifications = 0;
        service.PropertyChanged += (_, _) => notifications++;
        first.Refresh();
        Assert.Equal(1, notifications);

        var pending = service.ShowAsync(s_file);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var before = notifications;
        first.Refresh();
        Assert.Equal(before, notifications);
        finish.SetResult();
        await pending;
        await service.ShowAsync(AppContext.BaseDirectory);
        var reopened = Assert.IsType<PreviewSession>(service.Session);
        Assert.NotSame(first, reopened);
        before = notifications;
        first.Refresh();
        Assert.Equal(before, notifications);
        reopened.Refresh();
        Assert.Equal(before + 1, notifications);
        await service.CloseAsync();
        before = notifications;
        reopened.Refresh();
        Assert.Equal(before, notifications);
    }

    [Fact]
    public async Task OnlyLastOwnerReleasesTheAttachedVisual()
    {
        var releases = 0;
        var context = PreviewContext.Read(s_file);
        var first = Session(context, () => releases++);
        var detach = first.Attach();
        var second = new PreviewSession(context, first.Render);
        first.TransferVisualTo(second);
        await first.DisposeAsync();
        Assert.NotEqual(first.RenderKey, second.RenderKey);
        Assert.Equal(first.VisualKey, second.VisualKey);
        Assert.False(first.IsAttached);
        Assert.True(second.IsAttached);
        var closing = second.DisposeAsync().AsTask();
        Assert.False(closing.IsCompleted);
        Assert.Equal(0, releases);
        detach();
        await closing.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await second.DisposeAsync();
        Assert.Equal(1, releases);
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
