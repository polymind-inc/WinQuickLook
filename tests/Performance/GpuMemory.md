# WebView2 GPU process memory for #421

Updating one mounted code view reduced the mixed workload's GPU process
peak by 14.81 MiB (13.5%) relative to the [three changes together](CodeViewTrials.md).
Combined peak private memory fell by 13.99 MiB. It still exceeded fresh
controls by 14.78 MiB (5.2%). Keep fresh controls as the release choice
until a safe implementation passes the [Explorer comparison](README.md).

## Direct measurements on 2026-12-26

Each row averages two runs in opposite order. GPU and total are separate
maxima in MiB of process private bytes. Total includes the app and its
children. These counters do not measure VRAM or identify GPU allocations.
Timing columns average per-run request-to-visible-marker statistics in ms
for the third and later files of each consecutive C# sequence.

### Mixed files

| Code view policy | GPU | Total | Median | p95 |
| --- | ---: | ---: | ---: | ---: |
| Fresh control per file | 77.85 | 285.96 | 157.63 | 175.55 |
| Two alternating, detach between uses | 109.42 | 314.73 | 80.54 | 122.61 |
| Two mounted, switch opacity | 110.11 | 314.05 | 52.83 | 79.48 |
| One mounted, update in place | 94.61 | 300.74 | 54.31 | 66.02 |

Both two-view variants patch the DOM and retire each control after
three displays. The single-view prototype patches the visible document
and retires it after six displays. This changes both residency and lifetime.
There can still be two controls during replacement. Other web formats
always get a new control.

The single-view GPU peaks were 94.25 and 94.97 MiB. Both combined peaks
occurred at zero-based index 44, while preparing Markdown after six C#
files. The samples fell 69 and 62 ms after the request, before the code
view closed at 82 and 92 ms respectively. Across the transition the GPU
process stayed near 93–94 MiB. Its own maximum came later, at index 54
in both runs. Reducing overlap at index 44 could help the combined peak
even if the GPU process retains its allocations.

### Consecutive C# files

| Code view policy | GPU | Total | Median | p95 |
| --- | ---: | ---: | ---: | ---: |
| Fresh | 76.78 | 277.13 | 153.94 | 195.93 |
| Two alternating | 109.45 | 308.54 | 92.28 | 161.84 |
| Two alternating, opaque background | 108.46 | 310.24 | 86.59 | 153.58 |
| Two alternating, low memory target while idle | 109.68 | 310.12 | 91.21 | 166.62 |
| Two mounted | 97.41 | 297.96 | 57.62 | 157.62 |
| Two mounted, low memory target while idle | 99.52 | 298.12 | 60.90 | 157.50 |
| Two mounted, collapse inactive view | 114.15 | 314.74 | 80.23 | 144.53 |
| One mounted | 95.16 | 289.50 | 57.82 | 140.25 |

With one mounted view, GPU private bytes at marker detection stayed near
74 MiB for the first six files in both runs. At file seven a replacement
loaded at full size before the first view closed. Both readings rose to
87 MiB and stayed elevated. The timing suggests a cost to replacement
that survives closure. These traces cannot attribute it to a particular
buffer, cache or driver. Keeping two views mounted helped in this sequence
but gave no comparable memory saving in the mixed sequence.

## Memory hints and suspension

The idle view reported [MemoryUsageTargetLevel](https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/winrt/microsoft_web_webview2_core/corewebview2?view=webview2-winrt-1.0.3719.77#memoryusagetargetlevel)
as Low on all 28 requests per run. The prototype restored Normal on reuse.
The hint produced no consistent peak reduction. All 56 immediate desktop
[TrySuspendAsync](https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/winrt/microsoft_web_webview2_core/corewebview2?view=webview2-winrt-1.0.3719.77#trysuspendasync)
calls threw COM exceptions. The API requires the controller to be invisible.
XAML detachment alone did not reliably establish that state.

In separate Windows Sandbox runs, suspension succeeded 0/24 times immediately,
2/24 after 30 ms and 24/24 after 300 ms. Failures returned 0x8007139F
(invalid state). Waiting in cleanup changes the switching cadence. Even
the successful run reached 59.80 MiB versus 58.34 MiB without suspension.
There is no evidence here for adding a delay to rapid switching.

## Scope and next experiment

- The desktop used Windows 11 26300.10253, i7-14700, 63.8 GiB, WebView2
  159.0.4402.78 and an isolated x64 Release Native AOT build based on the
  working changes over `3f75c4b`. Each run used a new app process and
  called the preview service directly. The driver waited 12 ms before
  each request. Web markers used a screen patch and TXT used UI Automation.
  Memory sampling targeted 25 ms, with WebView2 process roles mapped by PID.
- The 24 code runs used 42 files each (40 timed). The eight mixed runs
  used the first 56 files of the #420 sequence (22 timed). All 1,456
  markers appeared and every initialized view logged a close. Six attempted
  smaller-layout runs still displayed code at 1424 × 967 at scale 1. They
  provide no size comparison. Two unsuccessful suspension runs are also
  omitted from the code table.
- Sandbox used one run per variant, 36 C# files and process samples 75 ms
  after each preview operation completed. With two alternating views,
  reducing the area from 1366 × 751 to 712 × 491 changed the sampled peak
  from 58.34 to 57.39 MiB. The guest did not reproduce the desktop gap
  between fresh and alternating views. Size effects on hardware remain open.
- The [single-view comparison](CodeViewInterval.md) varies the retirement
  interval independently of the number of views.
  Track renderer growth and overlap when switching to Markdown. In-place
  updates can change the visible file before publication. Verify cancellation,
  late completion, rollback on failure and retention of the previous visual
  before running the full three-pass Explorer comparison. These direct
  diagnostics do not establish release readiness.
