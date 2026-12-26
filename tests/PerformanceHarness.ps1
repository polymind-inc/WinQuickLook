#Requires -Version 7.0
# The normal check never starts Explorer or the instrumented app.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Performance/Report.ps1"
Add-Type -Path "$PSScriptRoot/Performance/Resources.cs"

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
$record.Type = 'cs'
try {
    Get-PreviewMeasurement $record $trace
    throw 'Accepted a fallback as a successful code preview.'
} catch {
    if ($_.Exception.Message -notlike 'Invalid Format*') { throw }
}
