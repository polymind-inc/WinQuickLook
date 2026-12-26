#Requires -Version 7.0
# The normal check never starts Explorer or the instrumented app.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Performance/Report.ps1"

# Simulate running the benchmark after the Explorer smoke test.
if (!('PreviewTestWindow' -as [type])) { Add-Type -Path "$PSScriptRoot/ExplorerWindow.cs" }
. "$PSScriptRoot/Performance/Environment.ps1"
if (![PreviewTestWindow].GetMethod('HitTest') -or ![PreviewTestWindow].GetMethod('GetForegroundWindow') -or
    ![PerformanceWindow].GetMethod('keybd_event') -or ![PreviewResources].GetMethod('Begin')) {
    throw 'The Explorer and performance window helpers must coexist.'
}

# A second run must skip registration even when PowerShell caches identical source.
& {
    function Add-Type { throw 'Attempted to register an already loaded benchmark type.' }
    . "$PSScriptRoot/Performance/Environment.ps1"
}

# Simulate both Evergreen installation scopes without touching the registry.
& {
    function Get-ItemProperty {
        [CmdletBinding()]
        param([string]$LiteralPath, [string]$Name)

        if ($Name -ne 'pv') { throw 'Expected the product version.' }
        switch ($LiteralPath) {
            'HKLM:/SOFTWARE/WOW6432Node/Microsoft/EdgeUpdate/Clients/{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}' {
                if ($null -ne $machine) { @{ pv = $machine } }
                else { Write-Error 'Missing machine registration.' }
            }
            'HKCU:/SOFTWARE/Microsoft/EdgeUpdate/Clients/{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}' {
                @{ pv = $user }
            }
            default { throw "Unexpected runtime path: $LiteralPath" }
        }
    }

    $machine = '159.0.4402.78'
    $user = '158.0.1234.56'
    if ((Get-WebView2RuntimeVersion) -ne $machine) { throw 'Missing machine runtime.' }
    foreach ($machine in $null, '', '0.0.0.0', 'invalid') {
        if ((Get-WebView2RuntimeVersion) -ne $user) { throw 'Missing per-user runtime.' }
    }
    $user = '0.0.0.0'
    if ($null -ne (Get-WebView2RuntimeVersion 3>$null)) { throw 'Accepted an invalid runtime.' }
}

$native = foreach ($i in 0..99) { New-PerformanceSample Native $i }
$mixed = foreach ($i in 0..99) { New-PerformanceSample Mixed $i }
foreach ($samples in $native, $mixed) {
    if (($samples.Name | Sort-Object -Unique).Count -ne 100 -or
        ($samples.Marker | Sort-Object -Unique).Count -ne 100 -or
        ($samples.Name -join ',') -ne (($samples.Name | Sort-Object) -join ',')) {
        throw 'The benchmark requires 100 distinct ordered samples and markers.'
    }
    foreach ($sample in $samples) {
        if (!$sample.Body.Contains($sample.Marker)) { throw 'Missing body marker.' }
    }
}
if ($native.Type -ne 'txt' -or ($mixed[0..9].Type -join ' ') -ne 'cs cs cs cs md txt html txt cs cs') {
    throw 'Unexpected benchmark sequence.'
}
$eligible = Get-RepeatedCode $mixed
if ($eligible.Count -ne 38 -or ($eligible[0..3].Index -join ',') -ne '2,3,10,11') {
    throw 'Counted cold or interrupted switches as reuse opportunities.'
}
$stats = Get-Distribution (20..1)
if ($stats.Median -ne 10.5 -or $stats.P95 -ne 19 -or (Get-BaselineRange @(7, 1, 4)).Spread -ne 6) {
    throw 'Wrong median, nearest-rank p95 or spread.'
}
$record = @{ Index = 0; Type = 'txt'; Input = 0L; Visible = [Diagnostics.Stopwatch]::Frequency }
$trace = '0 Request=10 Read=20 Decoded=30 Ready=40'
$row = Get-PreviewMeasurement $record $trace
if ($row.VisibleMs -ne 1000 -or $null -ne $row.NavigateMs) { throw 'Bad native timing.' }
if ($row.Reused) { throw 'Counted a native sample as reuse.' }
$record.Type = 'cs'
$webTrace = '0 Request=10 Read=20 Decoded=30 Format=40 Formatted=50 Initialize=60 Initialized=70 Navigate=80 Navigated=90 Ready=100'
if ((Get-PreviewMeasurement $record $webTrace).Reused -or !(Get-PreviewMeasurement $record "$webTrace Reused=65").Reused) {
    throw 'Expected only an explicit reuse marker to count.'
}
try {
    Get-PreviewMeasurement $record $trace
    throw 'Accepted a fallback as a successful code preview.'
} catch {
    if ($_.Exception.Message -notlike 'Invalid Format*') { throw }
}
