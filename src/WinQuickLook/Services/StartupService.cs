using System;
using System.Diagnostics;
using System.Threading.Tasks;

using Windows.ApplicationModel;

namespace WinQuickLook.Services;

internal static class StartupService
{
    public static async Task<StartupTaskState?> GetStateAsync(bool? enable = null)
    {
        try
        {
            var task = await StartupTask.GetAsync("WinQuickLookTask");
            if (task.State == StartupTaskState.Disabled && enable == true)
            {
                return await task.RequestEnableAsync();
            }

            if (task.State == StartupTaskState.Enabled && enable == false)
            {
                task.Disable();
            }

            return task.State;
        }
        catch (Exception ex)
        {
            // Unpackaged builds have no startup registration.
            Debug.WriteLine(ex);
            return null;
        }
    }

    internal static (bool Checked, bool CanChange) MenuState(StartupTaskState? state) => state switch
    {
        StartupTaskState.Enabled => (true, true),
        StartupTaskState.Disabled => (false, true),
        StartupTaskState.EnabledByPolicy => (true, false),
        _ => (false, false)
    };
}
