# Run on an interactive Windows desktop with WinQuickLook closed.
# dotnet build src/WinQuickLook -p:Platform=x64 -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true
param(
    [string]$Executable = "$PSScriptRoot/../src/WinQuickLook/bin/SelfContained/x64/Debug/net11.0-windows10.0.26100.0/win-x64/WinQuickLook.exe",
    [switch]$Gif,
    [switch]$ShellPreview,
    [string]$OfficeSamples
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;

public static class PreviewTestWindow
{
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] public static extern int GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg, IntPtr wParam,
        IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    public static int HitTest(IntPtr preview, int x, int y)
    {
        // WinUI routes caption and client input through different child windows.
        var target = WindowFromPoint(new System.Drawing.Point(x, y));
        if (GetAncestor(target, 2) != preview) throw new Exception("Preview is obscured");
        var point = (y << 16) | (x & 0xffff);
        if (SendMessageTimeoutW(target, 0x84, 0, point, 2, 1000, out var hit) == 0)
            throw new Exception("WM_NCHITTEST failed");
        return (int)hit;
    }
}
'@

function Send-ExplorerKey([string]$Key, [int]$Delay = 400) {
    if ([PreviewTestWindow]::GetForegroundWindow() -ne $handle -or $window.LocationURL -ne $url) {
        throw 'Test folder lost focus'
    }

    $keyboard.SendKeys($Key)
    Start-Sleep -Milliseconds $Delay
}

function Assert-PreviewTitleBar([IntPtr]$Preview, [string]$Name) {
    function Send-PreviewKey([string]$Key) {
        if ([PreviewTestWindow]::GetForegroundWindow() -ne $Preview) { throw 'Preview lost focus' }
        $keyboard.SendKeys($Key)
        Start-Sleep -Milliseconds 400
    }

    # WS_MINIMIZEBOX and WS_MAXIMIZEBOX must both be absent.
    if ([PreviewTestWindow]::GetWindowLong($Preview, -16) -band 0x30000) { throw 'Unexpected caption buttons' }
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($Preview)
    $scope = [System.Windows.Automation.TreeScope]::Descendants
    $title = $root.FindFirst($scope, [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name))
    $button = $root.FindFirst($scope, [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'FullScreen'))
    if (!$title -or !$button) { throw 'Missing file name or full screen button' }
    $bounds = $title.Current.BoundingRectangle
    # For First.txt the UTF-8 details are longer than the name, and both tooltip targets should fit their text.
    $details = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetNextSibling($title)
    if (!$details -or $details.Current.Name -notlike 'UTF-8*') { throw 'Missing file details' }
    $detailsWidth = $details.Current.BoundingRectangle.Width
    if ($bounds.Width -ge $detailsWidth -or $detailsWidth -ge $root.Current.BoundingRectangle.Width / 2) {
        throw "Title bar tooltip targets extend beyond the text (name $($bounds.Width) px, details $detailsWidth px)"
    }
    if ([PreviewTestWindow]::HitTest($Preview, $bounds.Left + $bounds.Width / 2, $bounds.Top + $bounds.Height / 2) -ne 2) {
        throw 'File name is not draggable (HTCAPTION)'
    }
    $bounds = $button.Current.BoundingRectangle
    if ([PreviewTestWindow]::HitTest($Preview, $bounds.Left + $bounds.Width / 2, $bounds.Top + $bounds.Height / 2) -ne 1) {
        throw 'Full screen button is not clickable (HTCLIENT)'
    }
    [void][PreviewTestWindow]::SetForegroundWindow($Preview)
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 400
    if ([PreviewTestWindow]::GetWindowLong($Preview, -16) -band 0xC00000) { throw 'Full screen retained WS_CAPTION' }
    Send-PreviewKey '{F11}'
    if (!([PreviewTestWindow]::GetWindowLong($Preview, -16) -band 0xC00000)) { throw 'F11 did not restore the caption' }
    Send-PreviewKey '{F11}'
    if ([PreviewTestWindow]::GetWindowLong($Preview, -16) -band 0xC00000) { throw 'F11 did not enter full screen' }
    Send-PreviewKey '{ESC}'
    Assert-Preview $Name
    if (!([PreviewTestWindow]::GetWindowLong($Preview, -16) -band 0xC00000)) { throw 'Escape did not restore the caption' }
    Send-PreviewKey '{ESC}'
    Assert-Preview
}

function Set-TestDetailsView {
    if ($window.LocationURL -ne $url) { throw 'Test folder changed' }
    $window.Document.CurrentViewMode = 4 # FVM_DETAILS
    $window.Document.GroupBy = 'System.Null'
    $window.Document.SortColumns = 'prop:System.ItemNameDisplay;'
    Start-Sleep -Milliseconds 400
}

function Assert-Preview([string]$Name, [switch]$Image, [string]$Content) {
    for ($i = 0; $i -lt 25; $i++) {
        $app.Refresh()
        if ($app.HasExited) { throw 'WinQuickLook exited unexpectedly' }

        $hwnd = $app.MainWindowHandle
        if (!$Name -and $hwnd -eq [IntPtr]::Zero) { return }
        if ($Name -and $hwnd -ne [IntPtr]::Zero) {
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
            $condition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
            # Text previews show the file contents. Folder summaries repeat the name.
            $scope = [System.Windows.Automation.TreeScope]::Descendants
            $matchesByName = $root.FindAll($scope, $condition)
            if ($Image) {
                $images = [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::Image)
                $namedImage = [System.Windows.Automation.AndCondition]::new($condition, $images)
                if ($root.FindFirst($scope, $namedImage)) { return }
            } elseif ($Name.EndsWith('.txt') -and $matchesByName.Count -gt 0) {
                if (!$Content) { $Content = [System.IO.Path]::GetFileNameWithoutExtension($Name) }
                $body = [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::NameProperty, $Content)
                if ($root.FindFirst($scope, $body)) { return }
            } elseif ($matchesByName.Count -ge 2) {
                $labels = $matchesByName | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text }
                if (@($labels).Count -ge 2) { return }
            }
        }
        Start-Sleep -Milliseconds 100
    }
    throw "Unexpected preview state. Expected file '$Name' (empty means hidden)"
}

$shell = New-Object -ComObject Shell.Application
$keyboard = New-Object -ComObject WScript.Shell
$folder = New-Item -ItemType Directory -Path (Join-Path $env:TEMP "WinQuickLook-$([guid]::NewGuid())")
$url = ([uri]$folder.FullName).AbsoluteUri
$first = Join-Path $folder.FullName 'First.txt'
$second = Join-Path $folder.FullName 'Second.txt'
$subfolder = Join-Path $folder.FullName 'SampleFolder'
$window = $null
$app = $null

try {
    Set-Content $first 'First' -NoNewline
    # Exercise CMultiLanguage activation and legacy decoding in the published app.
    $legacy = '日本語のファイル'
    [IO.File]::WriteAllText($second, $legacy, [Text.CodePagesEncodingProvider]::Instance.GetEncoding(932))
    New-Item -ItemType Directory -Path $subfolder | Out-Null
    $app = Start-Process -FilePath $Executable -WindowStyle Hidden -PassThru
    $shell.Explore($folder.FullName)

    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 250
        $window = $shell.Windows() | Where-Object LocationURL -EQ $url | Select-Object -First 1
        if ($window) { break }
    }
    if (!$window) { throw 'Explorer did not open the test folder' }

    $handle = [IntPtr]$window.HWND
    [void][PreviewTestWindow]::SetForegroundWindow($handle)
    Start-Sleep -Milliseconds 800
    Assert-Preview
    Set-TestDetailsView

    # Select, deselect others, scroll into view and focus the item.
    $window.Document.SelectItem($window.Document.Folder.ParseName('First.txt'), 29)
    Start-Sleep -Milliseconds 300
    Send-ExplorerKey '{F2}'
    Send-ExplorerKey ' '
    Assert-Preview
    Send-ExplorerKey '{ESC}'

    Send-ExplorerKey ' '
    Assert-Preview 'First.txt'
    $original = $app.MainWindowHandle
    # Exercise keyboard focus changes without a second Space, even on machines without Office.
    Send-ExplorerKey '{DOWN}'
    Assert-Preview 'Second.txt' -Content $legacy
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window changed on Down' }
    Send-ExplorerKey '{UP}'
    Assert-Preview 'First.txt'
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window changed on Up' }
    Assert-PreviewTitleBar $original 'First.txt'

    $window.Document.SelectItem($window.Document.Folder.ParseName('Second.txt'), 29)
    Start-Sleep -Milliseconds 300
    Send-ExplorerKey ' '
    Assert-Preview 'Second.txt' -Content $legacy
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window was recreated' }

    # Selection alone updates the visible preview. Duplicate notifications
    # must not toggle it closed or recreate the window.
    $window.Document.SelectItem($window.Document.Folder.ParseName('First.txt'), 29)
    Start-Sleep -Milliseconds 500
    Assert-Preview 'First.txt'
    foreach ($name in 'Second.txt', 'First.txt', 'Second.txt') {
        $window.Document.SelectItem($window.Document.Folder.ParseName($name), 29)
        Start-Sleep -Milliseconds 40
    }
    Start-Sleep -Milliseconds 500
    Assert-Preview 'Second.txt' -Content $legacy
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window changed during rapid switching' }
    Send-ExplorerKey ' '
    Assert-Preview
    $stream = [System.IO.File]::Open($first, 'Open', 'ReadWrite', 'None')
    $stream.Dispose()

    # Exercise the actual PreviewService chain, including text rejection and WinUI image creation.
    $imageBytes = [Convert]::FromBase64String('R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==')
    foreach ($name in 'picture', 'picture.TXT', 'picture.unusual', 'corrupt.unusual') {
        $sample = Join-Path $folder.FullName $name
        try {
            $image = $name -ne 'corrupt.unusual'
            $bytes = if ($image) { $imageBytes } else { $imageBytes[0..11] }
            [IO.File]::WriteAllBytes($sample, $bytes)
            Start-Sleep -Milliseconds 600
            $window.Document.SelectItem($window.Document.Folder.ParseName($name), 29)
            Start-Sleep -Milliseconds 300
            Send-ExplorerKey ' '
            Assert-Preview $name -Image:$image
            Send-ExplorerKey '{ESC}'
            Assert-Preview
            $stream = [IO.File]::Open($sample, 'Open', 'ReadWrite', 'None')
            $stream.Dispose()
        } finally {
            Remove-Item -LiteralPath $sample -ErrorAction SilentlyContinue
        }
    }

    $window.Document.SelectItem($window.Document.Folder.ParseName('SampleFolder'), 29)
    Send-ExplorerKey ' '
    Assert-Preview 'SampleFolder'
    # Both depend on the OverlappedPresenter cast, which Native AOT can trim.
    $app.Refresh()
    $preview = $app.MainWindowHandle
    $width = [System.Windows.Automation.AutomationElement]::FromHandle($preview).Current.BoundingRectangle.Width
    $limit = 640 * [PreviewTestWindow]::GetDpiForWindow($preview) / 96
    if ($width -gt $limit) { throw "Folder preview did not shrink to its content ($width px)" }
    if (!([PreviewTestWindow]::GetWindowLong($preview, -20) -band 8)) { throw 'Preview is not above Explorer' }
    Send-ExplorerKey '{ESC}'
    Assert-Preview
    if ($Gif) { & "$PSScriptRoot/ExplorerGif.ps1" }
    if ($ShellPreview -or $OfficeSamples) { & "$PSScriptRoot/ExplorerShell.ps1" }
    if ($OfficeSamples) {
        Write-Output 'Automated Explorer checks passed. Office document content is unverified.'
        Write-Output 'Manual check required before reporting Office navigation as passed: use the arrow keys in both directions and confirm the text inside each Word, Excel and PowerPoint document changes with the selection.'
    } else {
        Write-Output 'Explorer preview smoke test passed.'
    }
}
finally {
    if ($app -and !$app.HasExited) {
        $app.Kill()
        $app.WaitForExit()
    }
    if ($window -and $window.LocationURL -eq $url) { $window.Quit() }
    Remove-Item -LiteralPath $first, $second -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $subfolder) { [System.IO.Directory]::Delete($subfolder) }
    [System.IO.Directory]::Delete($folder.FullName)
}
