using System.IO;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;

namespace WinQuickLook.Extensions;

internal static class FileInfoExtensions
{
    public static FileStream OpenReadNoLock(this FileInfo fileInfo) => fileInfo.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    public static HRESULT OpenReadComStream(this FileInfo fileInfo, out IStream? stream) =>
        PInvoke.SHCreateStreamOnFileEx(fileInfo.FullName, (uint)(STGM.STGM_READ | STGM.STGM_SHARE_DENY_NONE), 0, false, null, out stream);
}
