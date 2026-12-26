# ExplorerPreview imports the same type. Assert-ExplorerFocus needs it in both drivers.
if (!('PreviewTestWindow' -as [type])) { Add-Type -Path "$PSScriptRoot/../ExplorerWindow.cs" }
if (!('PreviewResources' -as [type])) { Add-Type -Path "$PSScriptRoot/Resources.cs" }
if (!('PerformanceWindow' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PerformanceWindow
{
    [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hwnd, ref long point);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
'@
}

function Get-WebView2RuntimeVersion {
    # Evergreen can be registered per machine or only for the current user.
    $client = 'Microsoft/EdgeUpdate/Clients/{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}'
    foreach ($root in 'HKLM:/SOFTWARE/WOW6432Node', 'HKCU:/SOFTWARE') {
        $registration = Get-ItemProperty -LiteralPath "$root/$client" -Name pv -ErrorAction SilentlyContinue
        $version = $registration.pv -as [version]
        if ($version -gt [version]'0.0.0.0') { return $version.ToString() }
    }
    Write-Warning 'No valid Evergreen WebView2 Runtime version was found.'
}
