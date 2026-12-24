# Run through ExplorerPreview.ps1 -ShellPreview. With Office installed, pass
# -OfficeSamples pointing to a folder with sample.docx, sample.xlsx and sample.pptx.
$files = @('sample.rtf')
$binary = 'sample.wql-no-handler'
if ($OfficeSamples) {
    $files += 'sample.docx', 'sample.xlsx', 'sample.pptx'
    Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Office\ClickToRun\Configuration' -ErrorAction SilentlyContinue |
        Select-Object VersionToReport, Platform
}

function Assert-ShellPreview([string]$Name) {
    $extension = [IO.Path]::GetExtension($Name).TrimStart('.').ToUpperInvariant()
    $scope = [System.Windows.Automation.TreeScope]::Descendants
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    for ($i = 0; $i -lt 80; $i++) {
        $app.Refresh()
        if ($app.HasExited) { throw 'WinQuickLook exited unexpectedly' }
        if ($app.MainWindowHandle) {
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
            $labels = $root.FindAll($scope, $condition).Current.Name
            if ($Name -in $labels -and ($labels -like "$extension   ·   *")) { return }
        }
        Start-Sleep -Milliseconds 100
    }
    throw "The registered handler did not display $Name"
}

try {
    [IO.File]::WriteAllText((Join-Path $folder.FullName 'sample.rtf'), '{\rtf1\ansi WinQuickLook sample}')
    [IO.File]::WriteAllBytes((Join-Path $folder.FullName $binary), [byte[]](0, 1, 2, 3))
    foreach ($file in $files | Select-Object -Skip 1) {
        Copy-Item -LiteralPath (Join-Path $OfficeSamples $file) -Destination $folder.FullName
    }
    Start-Sleep -Milliseconds 800
    foreach ($name in $files) {
        $window.Document.SelectItem($window.Document.Folder.ParseName($name), 29)
        Start-Sleep -Milliseconds 300
        Send-ExplorerKey ' '
        Assert-ShellPreview $name
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $transform = $root.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
        $size = $root.Current.BoundingRectangle
        $transform.Resize($size.Width * 0.9, $size.Height * 0.9)
        Start-Sleep -Milliseconds 300
        Assert-ShellPreview $name
        [void][PreviewTestWindow]::SetForegroundWindow($handle)
        Start-Sleep -Milliseconds 250
        foreach ($item in $binary, $name, $binary) {
            $window.Document.SelectItem($window.Document.Folder.ParseName($item), 29)
            Start-Sleep -Milliseconds 70
        }
        Assert-Preview $binary
        Send-ExplorerKey '{ESC}'
        Assert-Preview
        $stream = [IO.File]::Open((Join-Path $folder.FullName $name), 'Open', 'ReadWrite', 'None')
        $stream.Dispose()
        Write-Output "Shell preview passed for $name"
    }
} finally {
    foreach ($name in ($files + $binary)) {
        Remove-Item -LiteralPath (Join-Path $folder.FullName $name) -ErrorAction SilentlyContinue
    }
}
