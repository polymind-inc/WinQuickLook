# Run through ExplorerPreview.ps1 -ShellPreview. With Office installed, pass
# -OfficeSamples pointing to a folder with sample.docx, sample.xlsx and sample.pptx.
param([hashtable]$Context, [string]$OfficeSamples)

$ErrorActionPreference = 'Stop'
if (!$Context) { throw [InvalidOperationException]::new('Run ExplorerPreview.ps1 -ShellPreview.') }
$folder, $app, $window, $handle, $url = $Context.Folder, $Context.App, $Context.Window, $Context.Handle, $Context.Url
Assert-ExplorerFocus
$files = @('sample.rtf')
$binary = 'sample.wql-no-handler'
Write-Output "Windows $([Environment]::OSVersion.Version) $([Runtime.InteropServices.RuntimeInformation]::OSArchitecture)"
if ($OfficeSamples) {
    # Keep the copies adjacent in name order even when Explorer hides extensions.
    $files += '01-Word.docx', '02-Excel.xlsx', '03-PowerPoint.pptx'
    $office = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Office\ClickToRun\Configuration' -ErrorAction SilentlyContinue
    if ($office.VersionToReport) { Write-Output "Office $($office.VersionToReport) $($office.Platform)" }
    else { Write-Output 'Record the Office version and architecture from File > Account > About.' }
}

# These labels belong to WinQuickLook. They cannot establish that an external
# handler has rendered the new document inside its own window.
function Assert-ShellHeader([string]$Name) {
    $extension = [IO.Path]::GetExtension($Name).TrimStart('.').ToUpperInvariant()
    $scope = [System.Windows.Automation.TreeScope]::Descendants
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    # Allow for cold activation and the Shell host's 15 second timeout.
    $null = Wait-ExplorerCondition "Shell preview header for $Name" -TimeoutMs 18000 -Probe {
        if ($app.MainWindowHandle -eq [IntPtr]::Zero) { return }
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $labels = $root.FindAll($scope, $condition).Current.Name
        $Name -in $labels -and ($labels -like "$extension · *")
    }
}

New-ExplorerSample $Context 'sample.rtf' ([Text.Encoding]::ASCII.GetBytes('{\rtf1\ansi WinQuickLook sample}'))
New-ExplorerSample $Context $binary ([byte[]](0, 1, 2, 3))
foreach ($file in $files | Select-Object -Skip 1) {
    $source = 'sample' + [IO.Path]::GetExtension($file)
    New-ExplorerSample $Context $file -Source (Join-Path $OfficeSamples $source)
}
Set-TestDetailsView
for ($index = 0; $index -lt $files.Count; $index++) {
    $name = $files[$index]
    Write-Output "Testing $name"
    Select-ExplorerItem $name
    Send-ExplorerKey ' '
    Assert-ShellHeader $name
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
    $transform = $root.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    $size = $root.Current.BoundingRectangle
    $transform.Resize($size.Width * 0.9, $size.Height * 0.9)
    Start-Sleep -Milliseconds 300
    Assert-ShellHeader $name
    if ($root.Current.BoundingRectangle.Width -ge $size.Width -and
        $root.Current.BoundingRectangle.Height -ge $size.Height) { throw "Could not resize $name" }
    [void][PreviewTestWindow]::SetForegroundWindow($handle)
    Start-Sleep -Milliseconds 250
    if ($index -eq 1) {
        # Follow keyboard focus through all three Office files in both directions.
        $originalHandle = $app.MainWindowHandle
        $current = 1
        foreach ($next in 2, 3, 2, 1) {
            $key = if ($next -gt $current) { '{DOWN}' } else { '{UP}' }
            Send-ExplorerKey $key
            Assert-ShellHeader $files[$next]
            if ($app.MainWindowHandle -ne $originalHandle) { throw "Preview window changed on $key" }
            $current = $next
        }
        Write-Output 'Office header changes and window reuse verified with Up/Down.'
    }
    foreach ($item in $binary, $name, $binary) {
        Select-ExplorerItem $item
        Start-Sleep -Milliseconds 70
    }
    Assert-Preview $binary
    Send-ExplorerKey '{ESC}'
    Assert-Preview
    Assert-FileReleased (Join-Path $folder.FullName $name)
    Write-Output "Shell header, resize, switching and file release verified for $name"
}

# Force a sharing violation on a file whose registered handler just worked.
$locked = [IO.File]::Open((Join-Path $folder.FullName 'sample.rtf'), 'Open', 'ReadWrite', 'None')
try {
    Select-ExplorerItem 'sample.rtf'
    Send-ExplorerKey ' '
    Assert-Preview 'sample.rtf'
    Send-ExplorerKey '{ESC}'
    Assert-Preview
} finally {
    $locked.Dispose()
}
Write-Output 'Locked RTF fell back to file details.'
