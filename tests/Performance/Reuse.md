# Code preview reuse experiment for [#421](https://github.com/polymind-inc/WinQuickLook/issues/421)

The trials below used two alternating controls. See the
[single-view Explorer results](SingleView.md) for the implementation
with a 24-display limit.

## Setup

Both experiments used the [#420 sample set and decision rule](README.md)
on Windows 11 x64 26300.10253, Intel Core i7-14700, 63.8 GiB RAM,
WebView2 159.0.4402.78 and .NET SDK 11.0.101. Each pair used a snapshot of
the same local changes on top of `3f75c4b`. The control build disabled the
pool in the benchmark copy. Both builds included the same timing probes.

Each experiment started with a smoke test, then three fresh runs and three
reuse runs. Each run started a new unpackaged x64 Release Native AOT process
for each of the native and mixed sequences. The comparison covers 38 eligible
code switches per mixed sequence, 114 per variant. Reported latencies are
medians of the three run statistics in milliseconds. Smoke data is excluded.

## Trial 1. Navigate on every switch

Alternating two controls and calling `NavigateToString` each time saved most
of the initialization cost (18.47 to 0.11 ms), but median navigation rose
from 44.86 to 64.12 ms across eligible samples. The end-to-end code median
fell from 189.40 to 186.68 ms, well inside the 27.34 ms baseline range.
Code p95 improved from 248.03 to 218.29 ms. Mixed CPU rose from 17.17 to
18.05 seconds and peak private memory from 290.93 to 327.87 MiB. One fresh
run still had six WebView2 children at the four-second post-close sample.
All three reuse runs had zero. We rejected this approach.

## Trial 2. Replace the generated source in a loaded document

The first two views navigate once each. Subsequent code switches use a
host call to replace the body, including all generated styles, in the
detached view. The call clears the selection and resets scrolling.
The page keeps its restrictive content security policy and disabled scripts.
This path never receives user HTML, Markdown or font documents.

The control run medians were 217.00, 216.82 and 189.11 ms. The baseline
spread of 27.89 ms exceeded 5% of the median, so the candidate needed to
beat 188.94 ms. All 114 eligible switches reused a view and no other
switch did. Median initialization fell from 19.26 to 0.11 ms. Updating
the body took 9.84 ms compared with 45.79 ms for a navigation.

| Metric | Fresh | Body replacement |
| --- | ---: | ---: |
| Eligible code median (ms) | 216.82 | 157.33 |
| Eligible code p95 (ms) | 249.71 | 216.56 |
| Mixed first / second (ms) | 457.78 / 188.99 | 448.82 / 155.75 |
| Mixed held key (ms) | 76.86 | 72.48 |
| Native median / p95 (ms) | 63.65 / 90.45 | 63.45 / 87.70 |
| Mixed active CPU (s) | 17.52 | 12.81 |
| Mixed peak private (MiB) | 290.79 | 342.92 |
| Mixed private after close (MiB) | 105.31 | 104.73 |

The lower latency and CPU cost came with a 52.14 MiB increase in peak
private memory, above the 14.54 MiB investigation threshold. The spare
could remain allocated while a separate Markdown view was loading.

## Follow-up. Release the spare before loading another document

The follow-up closes the spare as soon as the HTML, Markdown or font
handler starts. The visible control stays attached until replacement.
The earlier fresh build has no spare. We ran that control and the revised
candidate together in Windows Sandbox, separately from the desktop trials.
The guest reported Windows build 26100.10253 and 4 GiB RAM. The test
selected the copied 159.0.4402.78 runtime through
`WEBVIEW2_BROWSER_EXECUTABLE_FOLDER`. The registry probe reports the
guest's installed 159.0.4402.55. We retained the existing 50 ms private
memory samples in both runs to check peaks across successive groups of ten.

| Sandbox metric | Fresh | Early release |
| --- | ---: | ---: |
| Eligible code median (ms) | 188.40 | 158.26 |
| Eligible code p95 (ms) | 249.57 | 217.78 |
| Mixed first / second (ms) | 680.16 / 190.16 | 674.35 / 187.37 |
| Mixed held key (ms) | 86.23 | 90.17 |
| Native first / second (ms) | 162.72 / 72.40 | 162.94 / 76.95 |
| Native median / p95 (ms) | 62.27 / 74.46 | 62.47 / 82.66 |
| Native held key (ms) | 60.86 | 59.05 |
| Native active CPU (s) | 2.78 | 3.09 |
| Mixed active CPU (s) | 19.09 | 13.33 |
| Mixed peak private (MiB) | 264.91 | 266.20 |
| Mixed private after close (MiB) | 99.24 | 100.45 |
| Mixed app handles after close | 1,379 | 1,262 |

All 114 eligible switches and only those switches reused a view. The
30.14 ms reduction (16.0%) exceeded the baseline range of 14.84 ms and
5% of the baseline median (9.42 ms). Mixed CPU fell 30.2%. The 1.29 MiB
peak increase was within baseline variation. Across runs, peak private
memory in the last ten samples was 261–265 MiB fresh and 264–267 MiB
with reuse. Both variants grew from their first ten samples. These runs
only cover 100 files per process. The native p95 and CPU increases fell
within fresh ranges of 15.80 ms and 0.42 s respectively.

Idle CPU did not advance at the counter's resolution. Two mixed runs per
variant had no WebView2 processes at four seconds after close. The third
had seven fresh or six with reuse, with no measurable child CPU time
during seconds two through four. The benchmark terminates the app after
sampling, so those runs cannot establish when the children exited.
We repeated the revised mixed sequence three more times in a new guest
with up to 30 seconds allowed for shutdown. All three had zero children
at four seconds. Those checks are excluded from the latency comparison.

The revised smoke run observed the expected document markers, including
after a rapid reversal. Polling detected no two-files-old marker on either
reuse. The window stayed hidden after Escape and every sample could be
opened exclusively before terminating the process. Polling cannot exclude
a flash between samples or prove the exact point of cancellation.

## Physical desktop retest with early spare release

On 2026-12-26 we rebuilt both variants from the same working tree
(`3f75c4b` plus the final #421 changes) on the original desktop. Only the
control build bypassed the pool. We kept the 50 ms samples and checked
for remaining children once a second for up to 30 seconds if any were
present at four seconds. The order was one candidate smoke check, then
three runs per variant, fresh first. All 114 eligible switches reused a
view in the candidate. No other switches did.

| Desktop metric | Fresh | Early release |
| --- | ---: | ---: |
| Eligible code median (ms) | 189.03 | 185.23 |
| Eligible code p95 (ms) | 247.93 | 216.28 |
| Mixed first / second (ms) | 477.28 / 186.98 | 470.66 / 155.63 |
| Mixed median / p95 (ms) | 188.62 / 247.45 | 185.50 / 218.70 |
| Mixed held key (ms) | 69.86 | 81.64 |
| Native first / second (ms) | 111.91 / 76.01 | 117.84 / 86.09 |
| Native median / p95 (ms) | 63.68 / 85.65 | 63.46 / 93.34 |
| Native held key (ms) | 66.49 | 74.33 |
| Native active CPU (s) | 1.83 | 1.92 |
| Mixed active CPU (s) | 16.75 | 12.41 |
| Mixed peak private (MiB) | 291.60 | 323.88 |
| Mixed private after close (MiB) | 103.12 | 104.23 |
| Mixed app handles after close | 1,516 | 1,285 |

The eligible run medians were 216.471, 188.468 and 189.031 ms fresh
and 185.228, 185.301 and 157.422 ms with reuse. The 3.803 ms reduction
fell short of both the 28.003 ms baseline spread and the 9.452 ms
five-percent threshold. Across eligible samples, median initialization
fell from 18.48 to 0.11 ms and navigation or body replacement from 45.21
to 10.28 ms. Median publication-to-visible time rose from 80.44 to
109.53 ms. These stage medians are independent.

Mixed peak private memory increased by 32.28 MiB (11.1%), exceeding the
14.58 MiB allowance. All three candidate peaks occurred on code requests
(zero-based indices 83, 83 and 73) before the switch to Markdown. At the
combined peaks, the app used 102–105 MiB in both variants. The WebView2
process tree used 186–189 MiB fresh and 214–222 MiB with reuse.

All 12 measured sequences had zero children four seconds after close.
Idle CPU did not advance. In the separate candidate smoke check, the
window stayed hidden and exclusive file opens succeeded, but six children
were still present 30 seconds after Escape. The four-second sample showed
273 MiB combined private memory. The benchmark then terminated the app.
The rapid reversal and Escape sequence was only run on the candidate
in this retest, so the cause remains open.

## Decision for two alternating controls

Keep fresh controls for release. The physical desktop retest showed
lower code p95 and mixed CPU time, but the median improvement was within
baseline variation and the peak memory increase reproduced. The
[follow-up investigation](Investigation.md) separates the staging delay,
GPU process memory and renderer growth. The rapid-close case remains open.
