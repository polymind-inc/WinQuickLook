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

    [Theory]
    [InlineData(StartupTaskState.Enabled)]
    [InlineData(StartupTaskState.Disabled)]
    [InlineData(StartupTaskState.DisabledByUser)]
    [InlineData(StartupTaskState.DisabledByPolicy)]
    public async Task ReportsTheActualEnableResult(StartupTaskState result)
    {
        var task = new StartupTaskStub(StartupTaskState.Disabled, result);
        Assert.Equal(result, await StartupService.ApplyAsync(task, true));
        Assert.Equal(1, task.EnableRequests);
        Assert.Equal(0, task.DisableRequests);
    }

    [Fact]
    public async Task DisablesAnEnabledTaskAndReadsBackItsState()
    {
        var task = new StartupTaskStub(StartupTaskState.Enabled);
        Assert.Equal(StartupTaskState.Disabled, await StartupService.ApplyAsync(task, false));
        Assert.Equal(1, task.DisableRequests);
        Assert.Equal(0, task.EnableRequests);
    }

    [Theory]
    [InlineData(StartupTaskState.DisabledByUser)]
    [InlineData(StartupTaskState.DisabledByPolicy)]
    [InlineData(StartupTaskState.EnabledByPolicy)]
    [InlineData(StartupTaskState.Enabled)]
    [InlineData(StartupTaskState.Disabled)]
    public async Task ReadingOrRepeatingASettingNeverMutatesManagedTasks(StartupTaskState state)
    {
        var task = new StartupTaskStub(state);
        Assert.Equal(state, await StartupService.ApplyAsync(task, null));
        if (state != StartupTaskState.Disabled)
        {
            Assert.Equal(state, await StartupService.ApplyAsync(task, true));
        }
        if (state != StartupTaskState.Enabled)
        {
            Assert.Equal(state, await StartupService.ApplyAsync(task, false));
        }
        Assert.Equal(0, task.DisableRequests);
        Assert.Equal(0, task.EnableRequests);
    }

    private sealed class StartupTaskStub(StartupTaskState state, StartupTaskState result = StartupTaskState.Enabled)
        : StartupService.IStartupTask
    {
        public StartupTaskState State { get; private set; } = state;
        public int EnableRequests { get; private set; }
        public int DisableRequests { get; private set; }

        public Task<StartupTaskState> RequestEnableAsync()
        {
            EnableRequests++;
            return Task.FromResult(result);
        }

        public void Disable()
        {
            DisableRequests++;
            State = StartupTaskState.Disabled;
        }
    }
}
