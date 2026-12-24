using System;
using System.Diagnostics;
using System.Threading.Tasks;

using Windows.ApplicationModel;

namespace WinQuickLook.Services;

internal static class StartupService
{
    internal interface IStartupTask
    {
        StartupTaskState State { get; }
        Task<StartupTaskState> RequestEnableAsync();
        void Disable();
    }

    private sealed class WindowsStartupTask(StartupTask task) : IStartupTask
    {
        public StartupTaskState State => task.State;
        public Task<StartupTaskState> RequestEnableAsync() => task.RequestEnableAsync().AsTask();
        public void Disable() => task.Disable();
    }

    public static async Task<StartupTaskState?> GetStateAsync(bool? enable = null)
    {
        try
        {
            var task = await StartupTask.GetAsync("WinQuickLookTask");
            return await ApplyAsync(new WindowsStartupTask(task), enable);
        }
        catch (Exception ex)
        {
            // Unpackaged builds have no startup registration.
            Debug.WriteLine(ex);
            return null;
        }
    }

    internal static async Task<StartupTaskState> ApplyAsync(IStartupTask task, bool? enable)
    {
        var state = task.State;
        if (state == StartupTaskState.Disabled && enable == true)
        {
            return await task.RequestEnableAsync();
        }

        if (state == StartupTaskState.Enabled && enable == false)
        {
            task.Disable();
            return task.State;
        }

        return state;
    }

    internal static (bool Checked, bool CanChange) MenuState(StartupTaskState? state) => state switch
    {
        StartupTaskState.Enabled => (true, true),
        StartupTaskState.Disabled => (false, true),
        StartupTaskState.EnabledByPolicy => (true, false),
        _ => (false, false)
    };
}
