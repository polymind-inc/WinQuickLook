# One WebView2 per code sequence for #421

## Decision

Use the mounted code view for up to 24 published files. The Explorer
comparison improved steady-state code median by 56.9%, p95 by 61.9%
and mixed CPU time by 36.7%. Peak private memory stayed within the
baseline allowance. Two observations warrant further monitoring during
rapid browsing, the held-key delay and intermittent child processes
after Escape. Neither reproduced in the separate checks below.

The [two-control trials](Reuse.md) retained an extra view. The
[interval experiment](CodeViewInterval.md) found renderer growth in
long sequences without a limit. The implementation keeps one host,
patches generated source markup after selection commits, and replaces
the view on the next file after 24 displays. The old control can overlap
the incoming one until its visual detaches. Failed or busy views cannot
take a second update. No idle spare is retained. Markdown, HTML and
font previews have independent controls.

## Explorer comparison on 2026-12-26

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
