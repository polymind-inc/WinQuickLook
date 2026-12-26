# One WebView2 per code sequence for #421

## Decision

The staged update reuses the mounted code view for up to 24 published
files. Explorer code switching improved by 39.0% at the median and 25.0%
at p95 against fresh controls. Mixed CPU time fell by 38.4%. Mixed
held-key latency and post-close private memory exceeded the
[baseline allowances](README.md) and need follow-up before release.

The [two-control trials](Reuse.md) retained an extra view. The
[interval experiment](CodeViewInterval.md) found renderer growth in
long sequences without a limit. The implementation keeps one host,
patches generated source markup while the request is pending, and replaces
the view on the next file after 24 displays. The old control can overlap
the incoming one until its visual detaches. Failed or busy views cannot
take a second update. No idle spare is retained. Markdown, HTML and
font previews have independent controls.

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
