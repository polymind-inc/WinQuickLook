using System;

using Windows.Win32.Foundation;

using WinQuickLook.Services;
using WinQuickLook.Shell;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class ExplorerNavigationTests
{
    private readonly HWND _first = new(1);
    private readonly HWND _second = new(2);
    private readonly ExplorerNavigation _navigation;
    private HWND _foreground;
    private HWND _watched;
    private HWND _queried;
    private Action<ExplorerService.Selection?> _complete = null!;
    private (string? Path, bool Toggle) _applied;

    public ExplorerNavigationTests()
    {
        _navigation = new ExplorerNavigation(window => _watched = window, window => window == _foreground,
            (window, complete) =>
            {
                Assert.Equal(window, _watched);
                _queried = window;
                _complete = complete;
            }, (path, toggle) => _applied = (path, toggle));
        _foreground = _first;
        _navigation.Space(_first);
        _complete(new ExplorerService.Selection("a.txt"));
    }

    [Fact]
    public void WatchesSecondWindowBeforeQueryAndFollowsItsNewSelection()
    {
        _foreground = _second;
        _navigation.Space(_second);
        Assert.Equal(_second, _queried);
        Assert.Equal(_first, _navigation.Source);
        Assert.True(_navigation.Refresh());
        _complete(new ExplorerService.Selection("c.txt"));
        Assert.Equal(("c.txt", false), _applied);
        Assert.Equal(_second, _navigation.Source);
    }

    [Fact]
    public void ReturningToDisplayedPathDuringSpaceDoesNotToggleItClosed()
    {
        _navigation.Space(_first);
        Assert.True(_navigation.Refresh());
        _complete(new ExplorerService.Selection("a.txt"));
        Assert.Equal(("a.txt", false), _applied);
        Assert.True(_navigation.PendingSpace.IsNull);
    }

    [Fact]
    public void ReturningToOriginalWindowSupersedesPendingSpace()
    {
        _foreground = _second;
        _navigation.Space(_second);
        _foreground = _first;
        Assert.True(_navigation.ReturnToSource(_foreground));
        Assert.Equal(_first, _watched);
        Assert.True(_navigation.Refresh());
        _complete(new ExplorerService.Selection("d.txt"));
        Assert.Equal(("d.txt", false), _applied);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RejectedSpaceRestoresThePreviousWatcher(bool returned)
    {
        _foreground = _second;
        _navigation.Space(_second);
        var original = _complete;
        _foreground = returned ? _first : _second;
        original(new ExplorerService.Selection(null));
        Assert.Equal(_first, _watched);
        Assert.True(_navigation.PendingSpace.IsNull);
        if (returned)
        {
            Assert.NotSame(original, _complete);
            _complete(new ExplorerService.Selection("updated.txt"));
            Assert.Equal(("updated.txt", false), _applied);
        }
        else
        {
            Assert.Same(original, _complete);
            Assert.Equal(("a.txt", true), _applied);
        }
    }
}
