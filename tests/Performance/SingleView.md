# One WebView2 per code sequence for #421

## Decision

Ship fresh controls by default. Reuse is opt-in through
`WINQUICKLOOK_REUSE_CODE_VIEWS=1` until a direct comparison of the
updated implementation with fresh controls passes the [release criteria](README.md#decide-before-trying-reuse),
including held-key latency and private memory after close. The subsequent
cleanup comparisons used reuse on both sides. In Windows Sandbox, 26
consecutive C# previews created 26 controls with the variable unset or
set to `0`. With `1` they created two, on files 1 and 25.

With reuse enabled, the staged update reuses the mounted code view for up
to 24 published files. Explorer code switching improved by 39.0% at the median and 25.0%
at p95 against fresh controls. Mixed CPU time fell by 38.4%. The
Open button change reduced app memory after close. Deferring Close
until initialization finishes eliminated the residual children in the
interruption tests below. Shared cleanup also released the managed
WebView2 objects after interrupted navigation. The mixed p95 increase
did not consistently recur in the follow-up runs below.

The [two-control trials](Reuse.md) retained an extra view. The
[interval experiment](CodeViewInterval.md) found renderer growth in
long sequences without a limit. The implementation keeps one host,
patches generated source markup while the request is pending, and replaces
the view on the next file after 24 displays. The old control can overlap
the incoming one until its visual detaches. Failed or busy views cannot
take a second update. No idle spare is retained. Markdown, HTML and
font previews have independent controls.

## WebView2 process recovery

A browser exit, main renderer exit or unresponsive main renderer triggers
one fresh attempt for the current preview. This also applies when the first
navigation cannot finish. A second failure uses the next eligible handler.
An old view cannot restart a preview after a selection change or close.

In Windows Sandbox, a diagnostic build simulated a process failure during
initial navigation and recovered the highlighted C# preview. A second
failure selected plain text. We also stopped the test browser or renderer
after publication. Fresh C#, reused C# and HTML previews recovered without
another selection. Stopping the replacement renderer selected plain text
without creating a third control. Both slots were available at shutdown
in all seven cases.

## Tray exit and DOM regression tests

Tray exit waits for both WebView2 slots after canceling the preview. This
includes a controller still initializing before the first session exists.
The existing two-second shutdown deadline covers the entire operation.
Selection changes and Escape do not wait for other slots to drain.

In Windows Sandbox we invoked the tray exit path during the first HTML
and C# loads, directly and after hiding. All four cases had no published
session. In the first run, the first HTML initialization exceeded the
two-second deadline. Exit proceeded and Close followed while the dispatcher
was still running. The other three cases and all four in a repeat run
closed the controller before exit. Cleanup beyond the deadline is best effort.

`CodeViewDomTests` runs the production stage and commit scripts in
headless Microsoft Edge with a temporary profile. It compares C#, JSON,
XML and ASP updates with independently parsed documents and checks the
selection and both scroll offsets after layout. It skips when Edge is
unavailable.

## Mixed latency follow-up on 2026-12-27

We investigated the 12.32 ms mixed p95 increase in the shared cleanup
comparison below. The nearest-rank p95 of files 3–100 is the fifth
slowest switch. Before cleanup, 4, 3 and 3 switches exceeded 220 ms per
run. After cleanup, 5, 5 and 3 did. In the two runs with five, the gap
between the fifth and sixth slowest switches was 11–13 ms. Pooling all
294 switches per build gave 216.61 vs 218.67 ms at p95. We kept the
median of per-run p95 values as the primary metric.

Most of the difference arose between preview readiness and detection
of the visible document marker on fresh WebViews. As a sensitivity check
we replaced just that interval for each fresh load with the median for
the same file across the six runs. Recomputing the ranks reduced the
difference to 0.33 ms. This calculation cannot separate rendering time
from the time the driver took to detect the marker.

We repeated 100 mixed files per run in Explorer, alternating build order.
The diagnostic builds recorded browser process IDs, view cleanup and the
first WinUI Rendering notification after attachment. Faster polling shortened
the wait between screen reads after 120 ms on fresh WebView2 loads only.
The final pair used the same executables as the shared cleanup comparison.
Values are medians of per-run results in milliseconds.

| Method | Runs per build | Median before / after | p95 before / after |
| --- | ---: | ---: | ---: |
| Diagnostic, usual polling | 4 | 126.52 / 140.32 | 218.36 / 218.22 |
| Diagnostic, faster polling | 3 | 125.67 / 126.29 | 216.26 / 219.30 |
| Original executables, usual polling | 1 | 125.44 / 124.74 | 228.60 / 221.77 |

All 16 runs had 49 reuses and zero descendants four seconds after close.
With usual polling, the diagnostic builds each had one browser PID change
in 120 fresh loads. Those two switches took 480 and 458 ms. Excluding
them moved the affected runs' p95 by less than 0.5 ms. Across the 116
replacements per build that finished within the sequence, the elapsed
time from attaching the next session to finishing Close on the old view
was 0.77 ms at the median for both builds.

The p95 interval between the last two screen reads fell from 59.92 to
34.26 ms with faster polling. Rendering and screen capture can overlap.
The runs show variability in both the median and p95, with no consistent
slowdown attributable to cleanup.

## Shared cleanup on 2026-12-27

The control build already deferred Close until initialization completed.
The new build also removes event handlers on interrupted loads using the
same cleanup as published sessions. We repeated the three-run Explorer
protocol below. The timing builds contain no forced garbage collections.

| Metric | Before | After |
| --- | ---: | ---: |
| Eligible code median / p95 (ms) | 124.81 / 185.75 | 124.19 / 186.01 |
| Mixed first / second (ms) | 467.11 / 185.25 | 472.34 / 155.00 |
| Mixed subsequent median / p95 (ms) | 126.64 / 216.76 | 125.75 / 229.08 |
| Mixed held key (ms) | 82.54 | 85.76 |
| Mixed active CPU (s) | 11.02 | 10.61 |
| Mixed peak / after close (MiB) | 289.56 / 104.12 | 289.49 / 104.57 |
| Mixed app handles after close | 1,201 | 1,119 |
| Native subsequent median / p95 (ms) | 63.45 / 82.32 | 63.42 / 80.68 |
| Native held key (ms) | 80.97 | 81.88 |

All mixed runs had 49 reuses. All runs had zero descendants at four
seconds. The native text p95 increase from the earlier comparison did
not recur. Mixed p95 rose 12.32 ms, above the 10.84 ms allowance.
A separate mixed pair in reverse order measured 218.24 ms before and
253.45 ms after. In the main comparison all five slowest switches per
run created a new WebView2. Across those 90 fresh loads per build, pooled
p95 was 248.5 vs 253.5 ms. Initialization p95 was 53.4 vs 52.7 ms.
The measurements do not isolate a cause.

A separate diagnostic build tracked weak references. In Windows Sandbox
we interrupted HTML navigation on a cold load, on a warm load with and
without an initialization observer, and with Escape. All four controls
retained one WebView2 after forced collection and finalization. The new
build retained zero in all four cases and in seven additional scenarios.

On the host, an Explorer run of 100 mixed files followed by arrow repeats
and Escape closed all 33 views. Seven weak references still resolved at
about four seconds and none after diagnostic collection. Switching or
pressing Escape during initialization also left zero live targets after
collection. All three runs had zero descendants at four and ten seconds.
These checks establish collectability, not when a normal collection occurs.

## Interrupted initialization on 2026-12-27

Canceling the wait for WebView2 initialization could let Close return
before the controller existed. The new path detaches the view immediately
and closes it on the UI thread when initialization ends, even on timeout
or failure. Documents and fonts share two slots per window. An aborted
view holds its slot until cleanup so rapid changes cannot accumulate
initializing controls.

We opened a text file in Explorer, moved to HTML, then sent another
arrow key or Escape as soon as the probe logged initialization. The app
stayed running while we counted descendants after the window hid.

| Interruption | Before, 4 s / 10 s | After, 4 s / 10 s |
| --- | ---: | ---: |
| Switch to text | 6 / 6 | 0 / 0 |
| Escape | 6 / 6 | 0 / 0 |

Both original traces recorded initialization completion about 64 ms
after Close returned. Both new traces recorded completion before Close.
In the switch test the next text was published 47 ms before initialization
finished. One additional run per interruption also showed zero descendants
at four seconds with the fix. These targeted tests exercise a race and
do not measure its frequency during normal use.

The regular Explorer runs used the builds from the refactor below (B)
and the cleanup change, in order before, after, after, before, before,
after. Each run covered 100 native text and 100 mixed files. Values are
medians of three runs per build. Times are in milliseconds unless marked.

| Metric | Before | After |
| --- | ---: | ---: |
| Eligible code median / p95 | 124.58 / 185.56 | 124.56 / 185.70 |
| Mixed first / second | 458.83 / 155.24 | 458.58 / 184.72 |
| Mixed subsequent median / p95 | 125.15 / 218.80 | 125.36 / 224.91 |
| Mixed held key | 63.55 | 72.36 |
| Mixed active CPU (s) | 11.19 | 11.13 |
| Mixed peak / after close (MiB) | 292.50 / 104.91 | 289.62 / 103.56 |
| Native subsequent median / p95 | 63.59 / 82.23 | 64.01 / 93.04 |
| Native held key | 66.86 | 65.70 |
| Native active CPU (s) | 2.25 | 1.94 |
| Native peak / after close (MiB) | 88.94 / 89.64 | 88.90 / 89.17 |

All six mixed runs had the expected 49 reuses per 100 files. Every
regular run had zero descendants at four seconds. Reversal, Escape and
exclusive file access passed in the smoke run. Mixed results were within
the baseline allowances, including the 8.81 ms increase in held-key delay
against a baseline range of 51.17 ms.

Native text p95 increased by 10.81 ms, above the 4.45 ms allowance.
Key-down to request p95 rose from 54.96 to 62.22 ms. Request to visible
text p95 changed from 32.56 to 32.89 ms. These percentiles are independent.
A separate native-only pair in reverse order measured 91.90 ms before
and 96.74 ms after. The latter included one 7.16 s outlier with 7.14 s
before the request. These text runs created no WebViews. The cause of
the input delay remains open.

## Code update refactor on 2026-12-27

We repeated the Open button comparison protocol below, keeping the
deferred button state in both builds. A stored two callbacks per reused
session. B took the pending markup once and staged and revealed it
through the shared view. Both marked readiness before staging. Each
column shows the median of three runs, with latency in milliseconds.

| Metric | A | B |
| --- | ---: | ---: |
| Eligible code median / p95 | 124.31 / 187.44 | 124.15 / 185.44 |
| Mixed first / second | 480.51 / 155.21 | 463.92 / 96.13 |
| Mixed subsequent median / p95 | 125.39 / 218.16 | 126.67 / 217.81 |
| Mixed held key | 83.40 | 86.68 |
| Mixed active CPU (s) | 10.72 | 10.50 |
| Mixed peak / after close (MiB) | 289.14 / 219.32 | 291.17 / 104.22 |
| Mixed app alone after close (MiB) | 104.40 | 104.21 |
| Native subsequent median / p95 | 63.75 / 89.31 | 63.50 / 81.05 |
| Native held key | 60.61 | 66.17 |
| Native active CPU (s) | 2.20 | 1.89 |
| Native peak / after close (MiB) | 88.75 / 89.29 | 89.22 / 89.94 |

All 49 expected reuses occurred per mixed run. Smoke passed reversal,
Escape and exclusive file access. Changes in subsequent latency, held-key
latency, active CPU and peak memory were within the baseline allowances.

The large difference in combined post-close memory comes from intermittent
WebView2 shutdown. Six children remained at 4, 10 and 20 seconds in A's
first and third mixed runs and B's first. The app was then terminated.
The other three mixed runs and all six native runs had zero children
at four seconds. B's untimed mixed smoke run also had six children at
four seconds. These counts cannot establish a change in shutdown behavior.

A separate Windows Sandbox probe displayed six C# files per build and
tracked the generated HTML string for each of the five reused sessions
with a weak reference. Each string had 245,802 UTF-16 code units.
After a diagnostic collection while the document was still visible,
the current string survived in all five checks for A and none for B.
The view remained reusable in all ten checks. The Explorer benchmark
and shipping app do not force a collection.

## Open button retest on 2026-12-27

Both x64 Release Native AOT builds reused a single code view. We compared
`e602f7e` (A) with the same build deferring the disabled appearance of
Open until the existing 180 ms slow-load notification (B). Both reject
launches while loading. B also omits the flyout during pending renders.
The timing probes, desktop and workloads match the staged update test
below. We ran smoke on B and timed A, B, B, A, A, B. Values are medians
of three runs per build. Latencies are in milliseconds.

| Metric | A | B |
| --- | ---: | ---: |
| Eligible code median / p95 | 125.31 / 188.05 | 124.39 / 185.47 |
| Mixed first / second | 469.62 / 126.52 | 459.15 / 156.37 |
| Mixed subsequent median / p95 | 154.54 / 216.94 | 125.20 / 223.57 |
| Mixed held key | 85.98 | 69.50 |
| Mixed active CPU (s) | 10.42 | 10.61 |
| Mixed peak / after close (MiB) | 295.88 / 112.30 | 289.91 / 104.50 |
| Mixed app handles after close | 1,223 | 1,218 |
| Native first / second | 107.74 / 92.42 | 125.59 / 62.25 |
| Native subsequent median / p95 | 63.43 / 86.45 | 63.88 / 84.16 |
| Native held key | 81.21 | 66.37 |
| Native active CPU (s) | 2.00 | 2.03 |
| Native peak / after close (MiB) | 88.68 / 89.07 | 88.67 / 88.89 |

Mixed private memory four seconds after close fell from 112.27–112.73
to 100.89–105.00 MiB. The median drop of 7.80 MiB exceeded the 5.62 MiB
[allowance](README.md). All 12 sequences had zero residual children and
zero measured idle CPU. All 49 expected reuses per mixed run occurred.
Smoke passed reversal, Escape and exclusive file access.

The eligible code median changed by less than 1 ms. Mixed p95 and CPU
rose within their baseline ranges or 5% allowances. One new WebView2
at index 58 in B's second mixed run took 324.66 ms to initialize and
490.71 ms to display. Held-key latency fell in both workloads, including
native text. Three samples per workload cannot isolate a button effect.

In a separate Windows Sandbox diagnostic, each policy displayed 100 C#
files three times in one process. Four seconds after each close, app
private memory was 111.10, 121.99 and 137.39 MiB for A and 97.10, 97.66
and 98.06 MiB for B. A diagnostic collection after each sample cleared
all tracked views and sessions. The count of 32 KiB private regions
after the third collection was 1,115 for A and 15 for B. Three cycles
cannot establish a long-term plateau.

During all 285 reused updates in B the button remained enabled without
a flyout at the title commit check. Both launch paths rejected attempts
until the update completed. In three separate updates delayed by 360 ms,
the button became disabled and recovered with both menu items.

## Staged update retest on 2026-12-27

WebView2 can paint before the host receives a script result. The first
script now parses a detached template and leaves the old body in place
with interaction disabled. WinUI masks the control while changing the
title. Once the title commits and WinUI reaches a rendering callback,
the second script applies the template. Open remains disabled until
the script succeeds. A superseding selection retires the control during
either step. A trial that captured the previous page as a bitmap failed
the stale-content smoke check and was discarded.

Both x64 Release Native AOT builds used the same changes over `334f3aa`
on the desktop and runtime described below. We ran the [Explorer
comparison](README.md) three times per build, fresh first. Each cell
gives the median of the three runs. Times are in ms unless noted.

| Metric | Fresh | Staged reuse |
| --- | ---: | ---: |
| Eligible code median / p95 | 202.68 / 249.27 | 123.73 / 187.06 |
| Mixed first / second | 519.92 / 187.66 | 473.57 / 125.38 |
| Mixed subsequent median / p95 | 189.60 / 248.04 | 141.04 / 218.75 |
| Mixed held key | 78.57 | 96.47 |
| Mixed active CPU (s) | 17.53 | 10.80 |
| Mixed peak / after close (MiB) | 291.73 / 102.52 | 297.87 / 112.21 |
| Mixed app handles after close | 1,438 | 1,216 |
| Native first / second | 109.63 / 90.41 | 114.23 / 84.26 |
| Native subsequent median / p95 | 63.84 / 82.89 | 63.45 / 84.16 |
| Native held key | 66.15 | 66.59 |
| Native active CPU (s) | 2.08 | 2.11 |
| Native peak / after close (MiB) | 88.60 / 89.14 | 89.09 / 89.45 |

The 78.95 ms code median improvement exceeded the 28.41 ms baseline
range and the 10.13 ms threshold. The earlier in-place patch measured
93.46 ms on a separate run. Staging trades some of that gain for
consistent titles and content. The mixed runs reused all 147 expected
views, including the 114 qualifying switches. The 50-file sequence
created controls only for files 1, 25 and 49. Reversal, Escape during
loading and exclusive file opens after closing passed.

Mixed held-key latency rose by 17.90 ms against a 5.47 ms allowance.
The destination is a native text file at index 87. This measurement
includes input handling and the transition out of the code sequence.
After hiding, private memory rose by 9.69 MiB against a 5.13 MiB
allowance. All 12 timed sequences had zero idle CPU time and no
remaining child processes at four seconds. The additional private
memory was in the app process.

To check whether memory leveled off, a separate Windows Sandbox probe
ran four cycles of the first 40 mixed files in one app process per
policy. It called the preview service directly, waited 35 ms between
files and sampled app private memory four seconds after each close.
Fresh controls used 96.79, 99.89, 102.37 and 103.18 MiB. Reuse used
96.36, 104.19, 106.96 and 111.26 MiB with 19 reuses per cycle.
After a diagnostic full collection and finalization, private memory
was 102.59 versus 109.79 MiB, managed heap size was 1.89 versus
2.11 MiB and handle counts were 1,097 versus 996. Four cycles do
not establish a plateau or identify the allocation responsible.
The shipping app does not force a collection.

In Windows Sandbox, a probe held the result of staging for 350 ms.
The original body stayed unchanged and inert with the next document
in a detached template. Reversal, clearing selection and closing each
released the retired view before the probe returned. A 100-file check
across ten formats also caught scroll anchoring after node reuse.
With anchoring disabled, all 95 updates matched independently parsed
markup, cleared selection and reset scrolling, including 76 updates
starting below the top. All five controls closed.

## Earlier in-place patch retest on 2026-12-27

The previous title stays visible and Open stays disabled during a patch.
If another request supersedes the patch, the app immediately hides the
old control and discards the pending session. The mounted owner can close
on detach even if the script has not returned. An interrupted update
therefore needs a fresh control when returning to the previous file.

We repeated the comparison on the same desktop and runtime as the
original run below. Both builds used the same local changes over
`9cb6c3b`. The timing probe marks readiness before starting a patch
because the page can paint before the host call returns. The end-to-end
measurement still runs from Explorer key-down to visible content.
The table gives medians over three runs per build. Times are in ms
unless otherwise indicated.

| Metric | Fresh | One view |
| --- | ---: | ---: |
| Eligible code median / p95 | 216.79 / 249.16 | 93.46 / 96.52 |
| Mixed first / second | 451.46 / 187.48 | 466.29 / 94.23 |
| Mixed subsequent median / p95 | 189.11 / 248.24 | 94.86 / 219.11 |
| Mixed held key | 83.52 | 85.41 |
| Mixed active CPU (s) | 17.56 | 10.78 |
| Mixed peak / after close (MiB) | 288.27 / 105.02 | 290.58 / 109.86 |
| Mixed app handles after close | 1,550 | 1,217 |
| Native first / second | 128.72 / 59.61 | 119.98 / 84.41 |
| Native subsequent median / p95 | 63.42 / 83.59 | 63.47 / 93.21 |
| Native held key | 81.66 | 65.87 |
| Native active CPU (s) | 2.03 | 1.84 |
| Native peak / after close (MiB) | 88.96 / 89.41 | 88.51 / 88.94 |

The 123.33 ms code median gain exceeded the 0.22 ms baseline range
and the 10.84 ms threshold. All 147 expected reuses occurred, including
114 eligible switches. Mixed post-close memory increased 4.83 MiB
against a 5.25 MiB allowance. The native second preview and p95 were
also close to their respective limits. Idle CPU remained zero. All
12 timed sequences had zero child processes four seconds after hiding.
The previous intermittent shutdown observation remains worth monitoring.

The separate smoke checks passed reversal, Escape and exclusive file
opens. The 50-file Explorer run again created views only at files 1,
25 and 49. The two replacements took 246.76 and 187.09 ms.

In Windows Sandbox, a diagnostic build delayed the patch script by
300 ms and held its completion until the superseding action finished.
Returning to the first file, closing and clearing selection each hid
the old control immediately and closed it before releasing the delayed
completion. No late result replaced the current session. Repeating the
100-file content check below produced 95 matching updates, 66 nonzero
starting scroll positions and five closes for five controls.

## Original Explorer comparison on 2026-12-26

Both x64 Release Native AOT builds used a working snapshot on `3f75c4b`
with the same timestamp probes. The control disabled reuse in the
benchmark copy. Windows 11 26300.10253, Intel Core i7-14700, 63.8 GiB,
WebView2 159.0.4402.78. We ran smoke and a separate 50-file C# sequence,
then three fresh and three reuse runs using the [#420 method](README.md).
Each policy displayed 300 native and 300 mixed files. The table gives
medians of per-run measurements. Latencies are in milliseconds. Peak
and closed memory sum app and child private bytes.

| Metric | Fresh | One view |
| --- | ---: | ---: |
| Eligible code median / p95 | 216.32 / 249.44 | 93.25 / 95.14 |
| Mixed first / second | 488.55 / 216.12 | 477.43 / 92.64 |
| Mixed subsequent median / p95 | 188.65 / 249.44 | 94.03 / 218.73 |
| Mixed held key | 65.75 | 88.55 |
| Mixed active CPU (s) | 17.09 | 10.81 |
| Mixed peak (MiB) | 288.59 | 286.95 |
| Mixed after close (MiB) | 104.61 | 104.47 |
| Mixed app handles after close | 1,438 | 1,249 |
| Native first / second | 124.30 / 62.68 | 126.21 / 60.82 |
| Native subsequent median / p95 | 63.83 / 90.73 | 63.42 / 81.39 |
| Native held key | 82.22 | 66.35 |
| Native active CPU (s) | 2.08 | 2.14 |
| Native peak / after close (MiB) | 88.39 / 88.71 | 89.39 / 89.74 |

For the 38 third-or-later consecutive code files per mixed run, the
medians were 216.79, 203.42 and 216.32 ms fresh versus 93.18, 93.25 and
93.30 ms with reuse. The 123.07 ms gain exceeded both the 13.36 ms
baseline spread and 10.82 ms five-percent threshold. All 114 eligible
switches and all 33 second files reused a view. No other switch did.
The median host call took 2.04 ms. Fresh navigation took 45.82 ms.
The mixed peak difference of 1.64 MiB is smaller than the 14.43 MiB
allowance. Idle CPU remained zero at counter resolution.

## Additional checks

- The smoke run passed rapid reversal, visible markers, Escape during a
  switch and exclusive file opens. The mixed workload stops at six code
  files per streak. A separate 50-file Explorer run created controls at
  files 1, 25 and 49 and reused them on the other 47. Files 25 and 49
  took 187.04 and 188.07 ms. The median for files 3–50 was 93.33 ms.
- Mixed held-key delay increased 22.80 ms, beyond the 15.87 ms baseline
  spread. The reuse values ranged from 37.72 to 110.93 ms. A separate
  mixed run in reverse build order measured 45.27 ms reuse and 66.77 ms
  fresh. Eight repeated 12-step Up sequences from C# to TXT in a 20-file
  folder gave medians of 72.65 ms reuse and 82.44 ms fresh. The initial
  regression was inconclusive. These runs are excluded from the table.
- At four seconds after hiding, the first reuse mixed run had six child
  processes and 237.56 MiB combined private memory. Both later runs
  and all fresh runs had zero children. The separate mixed run saw zero
  children at 4, 10 and 20 seconds for each build. The original process
  was terminated after the four-second sample, so its exit time is unknown.

## Content validation

A separate instrumented build in Windows Sandbox cycled through 100
generated C#, XML, ASPX, JavaScript, JSON, TypeScript, Python, CSS, XAML
and C++ files. The probe selected the previous body and requested a
500 px vertical scroll before each update. The scroll position was
nonzero in 69 cases. All 95 patched bodies matched an independently
parsed copy of the new markup using `isEqualNode`. Each update ended
with zero scroll offsets and no selection. Five controls were created
and all five closed. The validation parser was absent from timed builds.
