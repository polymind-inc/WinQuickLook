# Measuring preview performance

Use this opt-in benchmark for [#420](https://github.com/polymind-inc/WinQuickLook/issues/420)
and when evaluating WebView2 reuse. Use PowerShell 7 x64 from the repository
root, the Release Explorer build prerequisites in [CONTRIBUTING.md](../../CONTRIBUTING.md)
and the same Windows 11 desktop for every build.

## Run

Build trusted local commits. Each build exports the committed app sources to a
fresh directory under `artifacts/Performance`, adds timestamp probes and publishes
an unpackaged x64 Release Native AOT executable. Working tree edits are excluded.
If a probe no longer matches exactly once, review the boundary in Build.ps1.

```powershell
$release = ./tests/Performance/Build.ps1 -Revision v4.0.0
$development = ./tests/Performance/Build.ps1 -Revision 108e896
```

Exit other WinQuickLook instances. Keep the desktop unlocked and idle with
Explorer unobscured. **These commands send Space, arrow keys and Escape.**
The driver checks the foreground window and test folder before every key-down.
Changing focus can abort the run. Allow several minutes for both builds.

```powershell
./tests/Performance/Measure.ps1 -Build $development -Smoke
$before = ./tests/Performance/Measure.ps1 -Build $release -Runs 3
$after = ./tests/Performance/Measure.ps1 -Build $development -Runs 3
foreach ($path in $before, $after) {
    $report = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    $report.Metadata
    $report.Summary | ConvertTo-Json -Depth 4
}
```

For revisions supporting staged code updates, use the same build twice.
The app reuses generated code previews by default. The measurement driver
uses fresh controls as its baseline unless `-ReuseCode` is set. Only the
instrumented build reads the benchmark switch.

```powershell
$build = ./tests/Performance/Build.ps1 -Revision HEAD
$fresh = ./tests/Performance/Measure.ps1 -Build $build -Runs 3
$reuse = ./tests/Performance/Measure.ps1 -Build $build -Runs 3 -ReuseCode
```

The mixed run checks all 49 expected updates at their individual positions
(three for smoke). A missing update, a fallback during staging or reuse in the
fresh run invalidates the comparison. The longest source group is six files,
so this sequence cannot test the 24-display limit.

The eight-item smoke run checks the desktop setup. Exclude it from comparisons.
Use identical warm-up, power, display scale, refresh rate, theme, WebView2
Runtime and background activity for comparisons. A new process starts each
sequence. The first preview includes process-local initialization. OS and
WebView2 disk caches can stay warm. Repeat in reverse order if the result is close.

## What the report measures

- **Native** opens 100 unique short TXT files. **Mixed** repeats ten files
  in the order CS, CS, CS, CS, Markdown, TXT, HTML, TXT, CS, CS with unique
  numbers. The C# inputs have 32 lines of code plus a marker. Both sets use
  UTF-8. Samples are synthetic and created in a new temporary folder.
- Space opens item 0. Each Down follows the previous visible result. The
  driver then holds Up by sending 12 key-downs about 30 ms apart followed
  by one key-up. `HeldLastMs` starts at the final key-down and ends when the
  expected destination is visible. Setup and close delays are outside latency
  measurements.
- The driver and app use the same Windows performance counter. `VisibleMs`
  spans the instant before key injection to the first positive content probe.
  For text the probe checks a visible UI Automation body marker. For web
  documents it reads a small patch of the test window looking for an indexed
  stripe painted by the test document. No pixels are saved. This is an
  end-to-end estimate including polling and automation overhead. UI Automation
  can precede actual pixel presentation. Compare like scenarios across builds.
- `InputToRequestMs` includes Explorer selection and debounce. `ReadDecodeMs`
  covers opening and decoding the file. `FormatMs`, `InitializeMs` and
  `NavigateMs` cover HTML generation, control construction through core
  initialization and navigation through completion. Reused samples have
  `StageMs` from script preparation to masking and `MaskedMs` until WinUI
  restores opacity. These measure app operations, excluding any additional
  delay in screen composition. `PresentationMs` measures
  session publication to visible content. Uninstrumented gaps include file
  metadata and layout preparation. Stage times need not sum to total latency.
- `Idle` covers two seconds before Space. `Active` spans the 100 previews,
  excluding the held-key test. `Closed` covers seconds two through four
  after the window hides. The job contains the app and its children. WebView2
  figures count **all** descendants, including helper processes. CPU time and
  process I/O bytes are interval deltas, including exited children. I/O
  includes probe writes and interprocess traffic. Private bytes are sampled
  every 50 ms and at boundaries, so short spikes can be missed. Total peak is
  the maximum simultaneous sum. Handles, process counts and private bytes are
  end-of-interval values.
- `report.json` includes environment metadata, individual samples, per-run
  metrics and summaries. Results use milliseconds, bytes and counts unless
  otherwise labeled. Only the report is intended for sharing. Build folders
  also contain binaries, WebView2 user data and temporary probe logs.

## Decide before trying reuse

Compare fresh controls and reuse on the same instrumented build,
changing only the feature under test. Repeat the baseline on the target
machine before making the decision. Record at least three valid runs per
variant. Keep these criteria fixed during the comparison. See the
[initial baseline](Baseline.md) for an example with the two control builds.

1. Compare first and second display separately. Pool items 3–100 for
   subsequent median and nearest-rank p95. For the reuse decision, compare
   the 38 third-or-later consecutive code previews per mixed run. Reset the
   streak at every non-code file.
2. For each metric, take the median of the per-run values and use the
   baseline range (maximum minus minimum) as the noise allowance. Require
   a reduction in the code median greater than both that range and 5% of its
   baseline median. Treat a smaller difference as inconclusive.
3. Investigate increases beyond the larger of the baseline range and 5%
   for code p95, first and second display, native switches, held-key delay,
   combined active CPU and peak and post-close private bytes. Check idle
   CPU, handle counts and residual children. Reject stale content or extra
   idle WebViews.
4. If resources grow after close, repeat open and close cycles in one
   process per mode. Document the cost, measured benefit and remaining
   uncertainty before accepting a regression. Keep the original thresholds
   for future comparisons.

For [#421](Baseline.md#reuse-decision), we accepted higher post-close
private bytes for faster code switching and lower CPU use. Ten cycles did
not establish a memory plateau. Recheck that trend when evaluating changes
to reuse or the WebView2 Runtime.
