# Preview performance baseline for #420

Both original builds create fresh WebView2 controls. Their comparison
establishes the starting point for [#421](https://github.com/polymind-inc/WinQuickLook/issues/421).
It cannot isolate the effect of #418.
See the [reuse decision](#reuse-decision) for the later same-build comparison.

## Conditions

- Windows 11 x64 build 26300.10253, Intel Core i7-14700, 63.8 GiB physical
  memory, WebView2 Runtime 159.0.4402.78, .NET SDK 11.0.101.
- Unpackaged x64 Release Native AOT. One development smoke run, then
  three native/mixed pairs on v4.0.0 (`04dd701`), followed by three pairs
  on the post-#418 baseline (`108e896`). Each sequence started a new app.
- [Sample set v1 and method](README.md#what-the-report-measures). Each build
  displayed 300 native TXT and 300 mixed items, plus six held-key sequences.
  All held-key sequences ended on the expected TXT item. Native timings use
  UI Automation, web timings use an on-screen document marker. Polling,
  instrumentation and rendering are included.

## Key-down to visible content

Times are in milliseconds. First, second and held-key results are medians
of three runs. Subsequent median and p95 pool 294 switches per row.

| Revision | Sequence | First | Second | Subsequent median | Subsequent p95 | Last held key |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 04dd701 | Native | 120.2 | 82.9 | 63.3 | 82.6 | 60.2 |
| 108e896 | Native | 126.9 | 60.7 | 63.7 | 92.2 | 65.9 |
| 04dd701 | Mixed | 458.5 | 187.4 | 189.1 | 247.5 | 82.6 |
| 108e896 | Mixed | 479.6 | 218.9 | 188.7 | 248.2 | 47.9 |

### Consecutive code previews

Each mixed run has 38 third-or-later consecutive code previews. Across all
114 per build, the following are independent stage medians in milliseconds.

| Revision | Input to request | Read and decode | Format | Initialize | Navigate | Ready to visible | Total |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 04dd701 | 48.6 | 0.8 | 0.5 | 18.1 | 45.3 | 76.8 | 190.2 |
| 108e896 | 49.5 | 0.7 | 0.5 | 18.6 | 48.0 | 86.5 | 216.3 |

## Resource use

Medians across runs. CPU is cumulative process time in seconds over the
100-item sequence. Peak private memory and process I/O are in MiB. The total
uses simultaneous samples, so individual peak values need not add up.

| Revision | Sequence and processes | CPU | Peak | Read | Written | Handles at end | Handles after close |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 04dd701 | Native, app only | 2.11 | 89.5 | 1.02 | 0.40 | 1031 | 998 |
| 108e896 | Native, app only | 2.23 | 88.7 | 1.02 | 0.40 | 1039 | 1007 |
| 04dd701 | Mixed, app | 1.86 | 107.1 | 7.36 | 1.82 | 1616 | 1623 |
| 04dd701 | Mixed, WebView2 | 15.63 | 187.4 | 60.51 | 28.80 | 2658 | 0 |
| 04dd701 | Mixed, total | 17.48 | 293.8 | 67.87 | 30.62 | 4282 | 1623 |
| 108e896 | Mixed, app | 1.88 | 105.9 | 7.36 | 1.82 | 1618 | 1644 |
| 108e896 | Mixed, WebView2 | 15.59 | 184.3 | 60.50 | 28.33 | 2658 | 0 |
| 108e896 | Mixed, total | 17.27 | 288.6 | 67.86 | 30.15 | 4276 | 1644 |

Idle private memory ranged from 43.3 to 43.8 MiB. CPU time did not advance
at the counter's resolution in the two-second idle intervals. No WebView2
children remained four seconds after hiding the preview. App private memory
at that point was 90.2 / 89.1 MiB after native sequences and 106.9 / 105.8 MiB
after mixed sequences (release / development). These measurements do not
establish long-term stability across multiple cycles in one process.

## Applying the thresholds to the fresh baseline

The [comparison rule](README.md#decide-before-trying-reuse) uses the spread
of the fresh runs. On `108e896` the three run medians for eligible switches
ranged from 202.57 to 216.50 ms. Their median was 216.188 ms, and the
13.929 ms spread exceeded 5% of that value. This baseline would require
a candidate below 202.259 ms,
along with the resource and regression checks. Run p95 values ranged from
249.47 to 249.75 ms. The first two previews in each sequence are too few
to characterize tail latency. Recheck marginal results with additional runs.

## Reuse decision

[PR #436](https://github.com/polymind-inc/WinQuickLook/pull/436) enables
reuse by default for up to 24 consecutive code previews. We accepted higher
post-close memory use because the median code switch improved by 60.94 ms,
exceeding the 28.50 ms noise allowance, and mixed CPU time fell by 38%.

The comparison used one instrumented x64 Native AOT build at `7cb003e`
with four Explorer runs per mode. These are medians of the per-run values
for the 100-item mixed sequence.

| Metric | Fresh | Reuse |
| --- | ---: | ---: |
| Median of 38 third-or-later consecutive code previews | 216.49 ms | 155.55 ms |
| Combined CPU time | 17.50 s | 10.78 s |
| Combined private bytes four seconds after close | 103.965 MiB | 112.271 MiB |

The post-close increase of 8.31 MiB exceeded the 5.20 MiB allowance.
In a separate test with one process per mode, post-close private bytes
grew by 7.24 MiB with reuse and 3.19 MiB with fresh controls from the
first to the tenth close. **A memory plateau remains unconfirmed.**

No child processes remained four seconds after any of the 20 closes.
Handles to exited processes accumulated in both modes. A minimal WinUI 3
app that initialized and closed WebView2 reproduced the handle growth on
Runtime 159.0.4402.78. The cause of the private byte increase remains open.
