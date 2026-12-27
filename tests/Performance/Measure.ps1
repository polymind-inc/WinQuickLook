#Requires -Version 7.0
# Opt-in. Sends real keys to a dedicated Explorer window on an idle x64 desktop.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Build,
    [ValidateRange(1, 20)][int]$Runs = 3,
    [switch]$Smoke
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../ExplorerHelpers.ps1"
. "$PSScriptRoot/Report.ps1"
Test-ExplorerPrerequisites
if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64' -or [IntPtr]::Size -ne 8) {
    throw 'Run from x64 PowerShell on x64 Windows.'
}
$Build = (Resolve-Path -LiteralPath $Build).Path
$commit = Get-Content -LiteralPath "$Build/commit.txt"
$exe = (Get-Item -LiteralPath "$Build/app/WinQuickLook.exe").FullName
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
. "$PSScriptRoot/Environment.ps1"

function Send-MeasurementKey([byte]$Key, [int]$Repeat = 1) {
    $flags = if ($Key -in 0x26, 0x28) { 1 } else { 0 }
    $down = $false
    try {
        for ($i = 0; $i -lt $Repeat; $i++) {
            if ($i) { Start-Sleep -Milliseconds 30 }
            Assert-ExplorerFocus
            foreach ($modifier in 16, 17, 18, 91, 92) {
                if ([PerformanceWindow]::GetAsyncKeyState($modifier) -lt 0) { throw 'Modifier pressed.' }
            }
            $stamp = [Diagnostics.Stopwatch]::GetTimestamp()
            [PerformanceWindow]::keybd_event($Key, 0, $flags, 0)
            $down = $true
        }
        $stamp
    } finally {
        if ($down) { [PerformanceWindow]::keybd_event($Key, 0, ($flags -bor 2), 0) }
    }
}

function Test-DocumentStripe([IntPtr]$Hwnd, [int]$Index) {
    # Sample only a small patch of the test window in physical pixels. Never persist pixels.
    $previous = [PerformanceWindow]::SetThreadDpiAwarenessContext([IntPtr](-4))
    $image = $graphics = $null
    try {
        $origin = 0L
        if (![PerformanceWindow]::ClientToScreen($Hwnd, [ref]$origin)) { return $false }
        $scale = [PreviewTestWindow]::GetDpiForWindow($Hwnd) / 96.0
        $image = [Drawing.Bitmap]::new([int](210 * $scale), [int](120 * $scale))
        $graphics = [Drawing.Graphics]::FromImage($image)
        $x = [BitConverter]::ToInt32([BitConverter]::GetBytes($origin), 0)
        $graphics.CopyFromScreen($x, [int]($origin -shr 32), 0, 0, $image.Size)
        for ($y = 0; $y -lt 120; $y += 5) {
            for ($i = 0; $i -lt 10; $i++) {
                $pixel = $image.GetPixel([int]((10 + 20 * $i) * $scale), [int]($y * $scale))
                $red = $i -eq 0 -or ($i -ge 2 -and $i -le 8 -and ($Index -band (1 -shl ($i - 2))))
                if ($red -and $pixel.R - $pixel.B -lt 100) { break }
                if (!$red -and $pixel.B - $pixel.R -lt 100) { break }
            }
            if ($i -eq 10) { return $true }
        }
        return $false
    } finally {
        if ($graphics) { $graphics.Dispose() }
        if ($image) { $image.Dispose() }
        [void][PerformanceWindow]::SetThreadDpiAwarenessContext($previous)
    }
}

function Wait-PreviewBody($Sample) {
    $match = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $Sample.Marker)
    $timeout = [Diagnostics.Stopwatch]::StartNew()
    while ($timeout.ElapsedMilliseconds -lt 15000) {
        $app.Refresh()
        if ($app.HasExited) { throw 'Benchmark app exited.' }
        $hwnd = $app.MainWindowHandle
        if ($hwnd -ne [IntPtr]::Zero -and $Sample.Type -ne 'txt') {
            if ($Smoke -and $Sample.Index -in 2, 3 -and (Test-DocumentStripe $hwnd ($Sample.Index - 2))) {
                throw 'Content from an earlier preview resurfaced.'
            }
            if (Test-DocumentStripe $hwnd $Sample.Index) { return [Diagnostics.Stopwatch]::GetTimestamp() }
        } elseif ($hwnd -ne [IntPtr]::Zero) {
            try {
                $root = [Windows.Automation.AutomationElement]::FromHandle($hwnd)
                $node = $root.FindFirst('Descendants', $match)
                if ($node -and !$node.Current.IsOffscreen -and $node.Current.BoundingRectangle.Width -gt 0) {
                    return [Diagnostics.Stopwatch]::GetTimestamp()
                }
            } catch [Windows.Automation.ElementNotAvailableException] {}
        }
        Start-Sleep -Milliseconds 5
    }
    throw "Timed out waiting for the visible body of sample $($Sample.Name)."
}

function Invoke-PreviewSequence([string]$Scenario, [int]$Run) {
    Test-ExplorerPrerequisites
    $count = if ($Smoke) { 8 } else { 100 }
    $folder = New-Item -ItemType Directory -Path (Join-Path $env:TEMP "WinQuickLook-$([guid]::NewGuid())")
    $context = @{ Folder = $folder; CreatedFiles = [Collections.Generic.List[string]]::new() }
    $url = ([uri]$folder.FullName).AbsoluteUri
    $log = "$output/$Scenario-$Run.log"
    $window = $app = $resources = $null
    try {
        $samples = foreach ($index in 0..($count - 1)) {
            $sample = New-PerformanceSample $Scenario $index
            New-ExplorerSample $context $sample.Name ([Text.Encoding]::UTF8.GetBytes($sample.Body))
            $sample
        }
        $start = [Diagnostics.ProcessStartInfo]::new($exe)
        $start.UseShellExecute = $false
        $start.WindowStyle = 'Hidden'
        $start.Environment['WQL_PERF_FOLDER'] = $folder.FullName
        $start.Environment['WQL_PERF_LOG'] = $log
        $start.Environment['WINQUICKLOOK_REUSE_CODE_VIEWS'] = if ($metadata.ForceFreshCodeViews) { '0' } else { '1' }
        $app = [Diagnostics.Process]::Start($start)
        $resources = [PreviewResources]::new($app)
        $shell.Explore($folder.FullName)
        $window = Wait-ExplorerCondition 'benchmark folder' -TimeoutMs 10000 -Probe {
            $shell.Windows() | Where-Object LocationURL -EQ $url | Select-Object -First 1
        }
        $handle = [IntPtr]$window.HWND
        [void][PreviewTestWindow]::SetForegroundWindow($handle)
        $null = Wait-ExplorerCondition 'benchmark focus' { [PreviewTestWindow]::GetForegroundWindow() -eq $handle }
        $window.Document.CurrentViewMode = 4
        $window.Document.GroupBy = 'System.Null'
        $window.Document.SortColumns = 'prop:System.ItemNameDisplay;'
        Start-Sleep -Milliseconds 800
        Select-ExplorerItem $samples[0].Name
        $resources.Begin()
        Start-Sleep -Seconds 2
        $idle = $resources.End()

        $resources.Begin()
        $inputs = foreach ($index in 0..($count - 1)) {
            $sample = $samples[$index]
            $stamp = if ($index) { Send-MeasurementKey 0x28 } else { Send-MeasurementKey 0x20 }
            $visible = Wait-PreviewBody $sample
            [pscustomobject]@{ Index = $index; Type = $sample.Type; Input = $stamp; Visible = $visible }
        }
        $active = $resources.End()
        if ($Scenario -eq 'Mixed' -and !$active.WebView2.PeakPrivateBytes) { throw 'No WebView2 children observed.' }
        $repeat = [Math]::Min(12, $count - 1)
        $stamp = Send-MeasurementKey 0x26 $repeat
        $visible = Wait-PreviewBody $samples[$count - 1 - $repeat]
        $heldMs = [Math]::Round(($visible - $stamp) * 1000.0 / [Diagnostics.Stopwatch]::Frequency, 3)
        if ($Smoke -and $Scenario -eq 'Mixed') {
            # Back at sample 0. Reverse a selection during loading, then close on another switch.
            $null = Send-MeasurementKey 0x28
            $null = Wait-PreviewBody $samples[1]
            $null = Send-MeasurementKey 0x28
            Start-Sleep -Milliseconds 65
            $null = Send-MeasurementKey 0x26
            Start-Sleep -Milliseconds 350
            $null = Wait-PreviewBody $samples[1]
            $null = Send-MeasurementKey 0x28
            Start-Sleep -Milliseconds 65
        }
        $null = Send-MeasurementKey 0x1B
        $null = Wait-ExplorerCondition 'hidden preview' { $app.MainWindowHandle -eq [IntPtr]::Zero }
        Start-Sleep -Seconds 2
        $resources.Begin()
        Start-Sleep -Seconds 2
        $closed = $resources.End()
        if ($Smoke) {
            $app.Refresh()
            if ($app.HasExited -or $app.MainWindowHandle -ne [IntPtr]::Zero) { throw 'Unexpected app state after Escape.' }
            foreach ($path in $context.CreatedFiles) {
                [IO.File]::Open($path, 'Open', 'Read', 'None').Dispose()
            }
        }
        $trace = Get-Content -LiteralPath $log
        $rows = foreach ($record in $inputs) {
            $line = $trace[$record.Index]
            if (!$line -or !$line.StartsWith("$($record.Index) ")) { throw 'Unexpected preview order.' }
            Get-PreviewMeasurement $record $line
        }
        [pscustomobject]@{
            Scenario = $Scenario; Run = $Run; Idle = $idle; Active = $active; Closed = $closed
            FirstMs = $rows[0].VisibleMs; SecondMs = $rows[1].VisibleMs; HeldLastMs = $heldMs
            SubsequentMs = Get-Distribution $rows[2..($count - 1)].VisibleMs
            Samples = $rows
        }
    } finally {
        if ($resources) { $resources.Dispose() }
        if ($app) {
            if (!$app.HasExited) { $app.Kill(); $app.WaitForExit() }
            $app.Dispose()
        }
        try {
            if ($window -and $window.LocationURL -eq $url) { $window.Quit() }
        } finally {
            foreach ($path in $context.CreatedFiles) { [IO.File]::Delete($path) }
            $folder.Delete()
        }
    }
}

$shell = New-Object -ComObject Shell.Application
$output = (New-Item -ItemType Directory -Path "$Build/run-$([guid]::NewGuid())").FullName
$metadata = [ordered]@{
    Commit = $commit; Build = 'x64 Release Native AOT'; Windows = [Environment]::OSVersion.Version.ToString()
    UBR = (Get-ItemProperty 'HKLM:/SOFTWARE/Microsoft/Windows NT/CurrentVersion').UBR
    Runtime = Get-WebView2RuntimeVersion
    ForceFreshCodeViews = Test-Path -LiteralPath "$Build/fresh-code-views"
    CPU = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name
    MemoryBytes = (Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory
    Samples = 'v1'; Method = 'QPC before key-down to visible UIA text or document stripe'; Smoke = [bool]$Smoke
    Runs = if ($Smoke) { 1 } else { $Runs }
}
Write-Host "Report folder: $output"
$results = foreach ($run in 1..$metadata.Runs) {
    foreach ($scenario in 'Native', 'Mixed') {
        Write-Host "Run $run/$($metadata.Runs) $scenario"
        $result = Invoke-PreviewSequence $scenario $run
        $result | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$output/$scenario-$run.json"
        $result
    }
}
$report = @{ Metadata = $metadata; Results = $results; Summary = @(Get-PerformanceSummary $results) }
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$output/report.json"
Write-Output "$output/report.json"
