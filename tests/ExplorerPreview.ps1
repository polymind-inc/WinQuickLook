#Requires -Version 7.0
# Run via ./eng/Check.ps1 -Explorer or rerun a previous build on an idle desktop.
param(
    [string]$Executable,
    [switch]$Gif,
    [switch]$ShellPreview,
    [string]$OfficeSamples
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ExplorerHelpers.ps1"
$OfficeSamples = Test-ExplorerPrerequisites -OfficeSamples $OfficeSamples
if (!$Executable) {
    $output = dotnet msbuild "$PSScriptRoot/../src/WinQuickLook/WinQuickLook.csproj" -getProperty:TargetDir `
        -p:Configuration=Debug -p:Platform=x64 -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true
    if ($LASTEXITCODE) { throw 'Could not locate the unpackaged Debug build.' }
    $Executable = Join-Path $output 'WinQuickLook.exe'
}
$Executable = (Resolve-Path -LiteralPath $Executable).Path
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

function Send-ExplorerKey([string]$Key) {
    Assert-ExplorerFocus
    $keyboard.SendKeys($Key)
}

function Get-RenameText {
    Assert-ExplorerFocus
    $element = [System.Windows.Automation.AutomationElement]::FocusedElement
    if ($element.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit) {
        $element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    }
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
    Assert-ExplorerFocus
    $window.Document.CurrentViewMode = 4 # FVM_DETAILS
    $window.Document.GroupBy = 'System.Null'
    $window.Document.SortColumns = 'prop:System.ItemNameDisplay;'
    Start-Sleep -Milliseconds 400
}

function Get-PreviewImageBounds([string]$Name) {
    $file = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $image = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Image)
    $condition = [System.Windows.Automation.AndCondition]::new($file, $image)
    Wait-ExplorerCondition "visible image $Name" {
        if ($app.MainWindowHandle -eq [IntPtr]::Zero) { return }
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $element = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($element -and !$element.Current.IsOffscreen) {
            $bounds = $element.Current.BoundingRectangle
            if ($bounds.Width -gt 0 -and $bounds.Height -gt 0) { return $bounds }
        }
    }
}

function Assert-Preview([string]$Name, [string]$Content) {
    if (!$Name) {
        $null = Wait-ExplorerCondition 'hidden preview' { $app.MainWindowHandle -eq [IntPtr]::Zero }
        return
    }

    $scope = [System.Windows.Automation.TreeScope]::Descendants
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    if ($Name.EndsWith('.txt')) {
        if (!$Content) { $Content = [IO.Path]::GetFileNameWithoutExtension($Name) }
        $body = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $Content)
    }
    $null = Wait-ExplorerCondition "preview of $Name" {
        if ($app.MainWindowHandle -eq [IntPtr]::Zero) { return }
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        if ($Name.EndsWith('.txt')) {
            return $root.FindFirst($scope, $condition) -and $root.FindFirst($scope, $body)
        }
        # File and folder summaries repeat the name in two text labels.
        $labels = $root.FindAll($scope, $condition) | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text }
        @($labels).Count -ge 2
    }
}

$shell = New-Object -ComObject Shell.Application
$keyboard = New-Object -ComObject WScript.Shell
$folder = New-Item -ItemType Directory -Path (Join-Path $env:TEMP "WinQuickLook-$([guid]::NewGuid())")
$context = @{ Folder = $folder; CreatedFiles = [Collections.Generic.List[string]]::new() }
$url = ([uri]$folder.FullName).AbsoluteUri
$first = Join-Path $folder.FullName 'First.txt'
$second = Join-Path $folder.FullName 'Second.txt'
$subfolder = Join-Path $folder.FullName 'SampleFolder'
$window = $null
$app = $null

try {
    Write-Host "Testing Explorer with $Executable"
    New-ExplorerSample $context 'First.txt' ([Text.Encoding]::UTF8.GetBytes('First'))
    # Exercise CMultiLanguage activation and legacy decoding in the published app.
    $legacy = '日本語のファイル'
    New-ExplorerSample $context 'Second.txt' ([Text.CodePagesEncodingProvider]::Instance.GetEncoding(932).GetBytes($legacy))
    New-Item -ItemType Directory -Path $subfolder | Out-Null
    $app = Start-Process -FilePath $Executable -WindowStyle Hidden -PassThru
    $shell.Explore($folder.FullName)

    $window = Wait-ExplorerCondition 'Explorer test folder' -TimeoutMs 7500 -Probe {
        $shell.Windows() | Where-Object LocationURL -EQ $url | Select-Object -First 1
    }

    $handle = [IntPtr]$window.HWND
    $context.App = $app
    $context.Window = $window
    $context.Handle = $handle
    $context.Url = $url
    [void][PreviewTestWindow]::SetForegroundWindow($handle)
    # Give the unpackaged app time to install its keyboard hook before testing rename input.
    Start-Sleep -Milliseconds 800
    $null = Wait-ExplorerCondition 'initial Explorer focus' {
        $window.LocationURL -eq $url -and [PreviewTestWindow]::GetForegroundWindow() -eq $handle
    }
    Assert-Preview
    Set-TestDetailsView

    Select-ExplorerItem 'First.txt'
    # F2 selects the stem. Explorer can hide the extension in the edit box.
    Send-ExplorerKey '{F2}'
    $null = Wait-ExplorerCondition 'First.txt rename editor' { (Get-RenameText) -in 'First', 'First.txt' }
    Send-ExplorerKey ' '
    $null = Wait-ExplorerCondition 'Space in the rename editor' { (Get-RenameText) -in ' ', ' .txt' }
    # Allow a wrongly intercepted Space time to open a preview.
    Start-Sleep -Milliseconds 400
    Assert-Preview
    Send-ExplorerKey '{ESC}'
    $null = Wait-ExplorerCondition 'rename cancellation' { $null -eq (Get-RenameText) }

    Send-ExplorerKey ' '
    Assert-Preview 'First.txt'
    $original = $app.MainWindowHandle

    # The first Escape belongs to the rename editor, the next to the preview.
    Send-ExplorerKey '{F2}'
    $null = Wait-ExplorerCondition 'rename with preview open' { (Get-RenameText) -in 'First', 'First.txt' }
    Send-ExplorerKey '{HOME}{RIGHT} '
    $null = Wait-ExplorerCondition 'cursor movement and Space while renaming' { (Get-RenameText) -in 'F irst', 'F irst.txt' }
    Send-ExplorerKey '{ESC}'
    $null = Wait-ExplorerCondition 'rename cancellation with preview open' { $null -eq (Get-RenameText) }
    Start-Sleep -Milliseconds 400
    Assert-Preview 'First.txt'
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window changed on rename cancellation' }
    Send-ExplorerKey '{ESC}'
    Assert-Preview

    Send-ExplorerKey ' '
    Assert-Preview 'First.txt'
    # Exercise keyboard focus changes without a second Space, even on machines without Office.
    Send-ExplorerKey '{DOWN}'
    Assert-Preview 'Second.txt' -Content $legacy
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window changed on Down' }
    Send-ExplorerKey '{UP}'
    Assert-Preview 'First.txt'
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window changed on Up' }
    Assert-PreviewTitleBar $original 'First.txt'

    # In icon view, Left/Right must follow the selection without another Space.
    Assert-ExplorerFocus
    $window.Document.CurrentViewMode = 1 # FVM_ICON
    Start-Sleep -Milliseconds 400
    Select-ExplorerItem 'First.txt'
    Send-ExplorerKey ' '
    Assert-Preview 'First.txt'
    Send-ExplorerKey '{RIGHT}'
    Assert-Preview 'Second.txt' -Content $legacy
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window changed on Right' }
    Send-ExplorerKey '{LEFT}'
    Assert-Preview 'First.txt'
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window changed on Left' }
    Send-ExplorerKey ' '
    Assert-Preview
    Set-TestDetailsView

    Select-ExplorerItem 'Second.txt'
    Send-ExplorerKey ' '
    Assert-Preview 'Second.txt' -Content $legacy
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window was recreated' }

    # Selection alone updates the visible preview. Duplicate notifications
    # must not toggle it closed or recreate the window.
    Select-ExplorerItem 'First.txt'
    Assert-Preview 'First.txt'
    foreach ($name in 'Second.txt', 'First.txt', 'Second.txt') {
        Select-ExplorerItem $name
        Start-Sleep -Milliseconds 40
    }
    Assert-Preview 'Second.txt' -Content $legacy
    if ($original -ne $app.MainWindowHandle) { throw 'Preview window changed during rapid switching' }
    Send-ExplorerKey ' '
    Assert-Preview
    Assert-FileReleased $first
    Assert-FileReleased $second

    # Exercise the actual PreviewService chain, including text rejection and WinUI image creation.
    $imageBytes = [Convert]::FromBase64String('R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==')
    foreach ($name in 'picture', 'image.TXT', 'photo.unusual', 'corrupt.unusual') {
        $image = $name -ne 'corrupt.unusual'
        $bytes = if ($image) { $imageBytes } else { $imageBytes[0..11] }
        New-ExplorerSample $context $name $bytes
        Select-ExplorerItem $name
        Send-ExplorerKey ' '
        if ($image) { $null = Get-PreviewImageBounds $name } else { Assert-Preview $name }
        Send-ExplorerKey '{ESC}'
        Assert-Preview
        Assert-FileReleased (Join-Path $folder.FullName $name)
    }

    Select-ExplorerItem 'SampleFolder'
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
    if ($Gif) { & "$PSScriptRoot/ExplorerGif.ps1" -Context $context }
    if ($ShellPreview -or $OfficeSamples) {
        & "$PSScriptRoot/ExplorerShell.ps1" -Context $context -OfficeSamples $OfficeSamples
    }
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
    try {
        if ($window -and $window.LocationURL -eq $url) { $window.Quit() }
    } finally {
        foreach ($path in $context.CreatedFiles) { [IO.File]::Delete($path) }
        if (Test-Path -LiteralPath $subfolder) { [IO.Directory]::Delete($subfolder) }
        [IO.Directory]::Delete($folder.FullName)
    }
}
