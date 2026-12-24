using System.Threading.Tasks;

using Windows.ApplicationModel;

using WinQuickLook.Services;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class StartupTests
{
    [Theory]
    [InlineData(StartupTaskState.Disabled, false, true)]
    [InlineData(StartupTaskState.Enabled, true, true)]
    [InlineData(StartupTaskState.DisabledByUser, false, false)]
    [InlineData(StartupTaskState.DisabledByPolicy, false, false)]
    [InlineData(StartupTaskState.EnabledByPolicy, true, false)]
    [InlineData(null, false, false)]
    public void ReflectsTheStateReturnedByWindows(StartupTaskState? state, bool enabled, bool canChange)
    {
        Assert.Equal((enabled, canChange), StartupService.MenuState(state));
    }

    [Fact]
    public async Task UnpackagedTestHostHasNoStartupRegistration()
    {
        Assert.Null(await StartupService.GetStateAsync());
    }
}
