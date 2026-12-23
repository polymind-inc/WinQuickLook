using System;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.System;
using Windows.Win32;
using Windows.Win32.UI.Shell;

using WinQuickLook.Preview;

namespace WinQuickLook.Shell;

internal static class AssociationService
{
    public static Guid? GetPreviewHandler(string extension)
    {
        Span<char> buffer = stackalloc char[40];
        var length = (uint)buffer.Length;
        var hr = PInvoke.AssocQueryString(ASSOCF.ASSOCF_INIT_IGNOREUNKNOWN, ASSOCSTR.ASSOCSTR_SHELLEXTENSION,
            extension, typeof(Windows.Win32.UI.Shell.IPreviewHandler).GUID.ToString("B"), buffer, ref length);

        return hr.Value == 0 && length > 1 && Guid.TryParse(buffer[..((int)length - 1)], out var clsid) ? clsid : null;
    }

    public static string? GetDefaultApp(string extension)
    {
        if (extension.Length == 0)
        {
            return null;
        }

        Span<char> name = stackalloc char[512];
        var length = (uint)name.Length;
        var hr = PInvoke.AssocQueryString(ASSOCF.ASSOCF_INIT_IGNOREUNKNOWN, ASSOCSTR.ASSOCSTR_FRIENDLYAPPNAME,
            extension, null, name, ref length);

        return hr.Value == 0 && length > 1 ? new string(name[..((int)length - 1)]) : null;
    }

    public static async Task<bool> OpenAsync(PreviewContext context, bool chooseApp)
    {
        if (context.IsDirectory)
        {
            var folder = await StorageFolder.GetFolderFromPathAsync(context.Path);
            return await Launcher.LaunchFolderAsync(folder);
        }

        var file = await StorageFile.GetFileFromPathAsync(context.Path);
        return await Launcher.LaunchFileAsync(file, new LauncherOptions { DisplayApplicationPicker = chooseApp });
    }
}
