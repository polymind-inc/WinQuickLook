function New-PerformanceSample([string]$Scenario, [int]$Index) {
    $marker = 'WQL{0:D3}' -f $Index
    $type = if ($Scenario -eq 'Native') { 'txt' } else {
        @('cs', 'cs', 'cs', 'cs', 'md', 'txt', 'html', 'txt', 'cs', 'cs')[$Index % 10]
    }
    $body = switch ($type) {
        'txt' { $marker }
        'cs' { $marker = "// $marker"; "$marker`n" + ("public class Example { public int Value => 42; }`n" * 32) }
        'md' { "# $marker`n`n**Example**" }
        'html' { "<h1>$marker</h1><p>Example</p>" }
    }
    [pscustomobject]@{ Index = $Index; Name = '{0:D3}.{1}' -f $Index, $type; Marker = $marker; Type = $type; Body = $body }
}

function Get-Distribution([double[]]$Values) {
    if (!$Values.Count) { throw 'No measurements.' }
    $ordered = $Values | Sort-Object
    $half = $Values.Count / 2
    [ordered]@{
        Count = $Values.Count
        Median = [Math]::Round(($ordered[[Math]::Ceiling($half) - 1] + $ordered[[Math]::Floor($half)]) / 2, 3)
        P95 = $ordered[[Math]::Ceiling(0.95 * $Values.Count) - 1]
        Min = $ordered[0]
        Max = $ordered[-1]
    }
}

# The first two code previews of each uninterrupted group can both create a
# control. Only the third and later ones are candidates for alternating reuse.
function Get-RepeatedCode($Samples) {
    $length = 0
    foreach ($sample in $Samples) {
        if ($sample.Type -ne 'cs') { $length = 0; continue }
        if (++$length -ge 3) { $sample }
    }
}

function Get-BaselineRange([double[]]$Values) {
    $stats = Get-Distribution $Values
    $stats.Spread = [Math]::Round($stats.Max - $stats.Min, 3)
    $stats
}

function Get-PerformanceSummary($Results) {
    foreach ($scenario in 'Native', 'Mixed') {
        $runs = @($Results | Where-Object Scenario -EQ $scenario)
        $subsequent = foreach ($run in $runs) { $run.Samples | Select-Object -Skip 2 }
        $summary = [ordered]@{
            Scenario = $scenario
            FirstMs = Get-BaselineRange $runs.FirstMs
            SecondMs = Get-BaselineRange $runs.SecondMs
            SubsequentMs = Get-Distribution $subsequent.VisibleMs
            RunMediansMs = Get-BaselineRange $runs.SubsequentMs.Median
            RunP95Ms = Get-BaselineRange $runs.SubsequentMs.P95
            HeldLastMs = Get-BaselineRange $runs.HeldLastMs
            ActiveCpuMs = Get-BaselineRange $runs.Active.Total.CpuMs
            PeakPrivateMiB = Get-BaselineRange ($runs | ForEach-Object { $_.Active.Total.PeakPrivateBytes / 1MB })
            ClosedPrivateMiB = Get-BaselineRange ($runs | ForEach-Object { $_.Closed.Total.PrivateBytes / 1MB })
        }
        if ($scenario -eq 'Mixed') {
            $code = foreach ($run in $runs) {
                Get-Distribution (Get-RepeatedCode $run.Samples).VisibleMs
            }
            $summary.CodeRunMediansMs = Get-BaselineRange $code.Median
            $summary.CodeRunP95Ms = Get-BaselineRange $code.P95
        }
        [pscustomobject]$summary
    }
}

# The mixed sequence never reaches the 24-display limit. Check every index
# so an accidental fallback or two identical configurations cannot pass.
function Assert-CodeReuse($Rows, [bool]$Enabled) {
    $previousCode = $false
    foreach ($row in $Rows) {
        $code = $row.Type -eq 'cs'
        if ($row.Reused -ne ($Enabled -and $previousCode -and $code)) {
            throw "Unexpected reuse at sample $($row.Index)."
        }
        $previousCode = $code
    }
}

function Get-PreviewMeasurement($InputRecord, [string]$Trace) {
    $times = @{}
    foreach ($pair in ($Trace.Split(' ') | Select-Object -Skip 1)) {
        $key, $ticks = $pair.Split('=')
        $times[$key] = [long]$ticks
    }
    $times.Input = $InputRecord.Input
    $times.Visible = $InputRecord.Visible
    function Get-Interval($From, $To) {
        if (!$times.ContainsKey($From) -or !$times.ContainsKey($To) -or $times[$From] -gt $times[$To]) {
            throw "Invalid $From to $To timing for sample $($InputRecord.Index)."
        }
        [Math]::Round(($times[$To] - $times[$From]) * 1000.0 / [Diagnostics.Stopwatch]::Frequency, 3)
    }
    $web = $InputRecord.Type -ne 'txt'
    $reused = $times.ContainsKey('Reused')
    if ($reused -ne $times.ContainsKey('Stage') -or
        ($reused -and ($InputRecord.Type -ne 'cs' -or $times.ContainsKey('Initialize')))) {
        throw "Incomplete or conflicting reuse trace for sample $($InputRecord.Index)."
    }
    [pscustomobject]@{
        Index = $InputRecord.Index
        Type = $InputRecord.Type
        VisibleMs = Get-Interval Input Visible
        InputToRequestMs = Get-Interval Input Request
        ReadDecodeMs = Get-Interval Read Decoded
        FormatMs = if ($web) { Get-Interval Format Formatted }
        Reused = $reused
        StageMs = if ($reused) { Get-Interval Stage Masked }
        MaskedMs = if ($reused) { Get-Interval Masked Reused }
        InitializeMs = if ($web -and !$reused) { Get-Interval Initialize Initialized }
        NavigateMs = if ($web -and !$reused) { Get-Interval Navigate Navigated }
        PresentationMs = Get-Interval Ready Visible
    }
}
