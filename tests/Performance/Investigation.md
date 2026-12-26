# Diagnosing WebView2 reuse in #421

The [desktop comparison](Reuse.md#physical-desktop-retest-with-early-spare-release)
found a delay after publication and higher peak private memory. Separate
diagnostic builds isolated the control lifecycle and process costs. The
shipping paths and the #420 benchmark were left unchanged.

## Time from publication to visible content

The normal code path adds the detached control to
`DocumentPreviewHandler.Staging` before replacing the body. `PreviewWindow`
sizes that hidden grid to 1 × 1. `WebPreview.CreateAsync` removes the control
before the keyed host attaches it at preview size. In the diagnostic runs
the full layout was 1424 × 967 XAML units.

Two passes opened 42 consecutive synthetic C# files per variant, swapping
the order within each pair on the second pass. The table pools switches
3–42 from both passes (80 per row). All numbers are independent medians
in milliseconds. “Loaded” is the full-size control's XAML event after
publication. “Visible” is the first successful marker check after publication.

| Control path | Request to publication | Loaded | Visible | Request to visible |
| --- | ---: | ---: | ---: | ---: |
| Fresh each time | 75.37 | 3.45 | 89.97 | 171.18 |
| Reuse through staging | 16.65 | 24.55 | 94.64 | 111.96 |
| Update while detached, then attach once | 4.23 | 2.00 | 60.33 | 64.86 |
| Two controls kept in one grid, toggle opacity | 4.29 | — | 58.61 | 63.01 |

With staging, 76 of 80 reused switches recorded a size change to 1 × 1.
The host factory ran within a median 0.72 ms of publication. Most of the
extra delay came later. Skipping staging for initialized controls eliminated
the small size changes and cut publication-to-visible time in both passes
(94.6 to 60.6 ms and 94.7 to 59.8 ms). Keeping both controls mounted gained
little more. These comparisons isolate the extra staging cycle as a whole.
They cannot assign the entire delay to resizing alone.

## Memory at the mixed workload peak

One 80-item mixed sequence per variant used the #420 file order, with
30 eligible code switches. Each row shows private MiB from the same instant
at that variant's maximum combined usage. The GPU column measures the GPU
process's private bytes. It does not measure video memory.

| Control path | App | Browser | Renderers | GPU | Utility and other | Total |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Fresh | 102.1 | 35.4 | 45.7 | 75.0 | 23.2 | 281.4 |
| Reuse through staging | 100.9 | 36.6 | 43.5 | 107.2 | 22.2 | 310.4 |
| Update while detached | 98.4 | 34.8 | 46.9 | 105.4 | 23.1 | 308.6 |

The GPU process accounted for the increase at the mixed peak. At marker
detection the fresh run had one renderer and both reuse runs had two on
all 30 eligible switches. Both controls remain live between switches with
reuse. Even with no staging, the peak remained 27.2 MiB above fresh.
Keeping the controls mounted in the code-only runs lowered GPU private
bytes at peak to 88–95 MiB from 111–113 MiB with staging. The counters
cannot identify particular graphics allocations.

## Memory during long code runs

On the physical desktop, combined renderer private memory sampled nearest
the visible marker grew from about 44 to 93 MiB between the first and last
ten files of a 100-file streak (medians excluding the first two files).
Skipping staging still gave 44 to 85 MiB. The corresponding total peaks
were 370.9 and 372.0 MiB. The two renderer processes stay alive across the
streak, whereas the shorter groups in the mixed sequence repeatedly end.

To isolate this growth we ran a separate test in Windows Sandbox with
WebView2 159.0.4402.78. The host application sampled the active control via
[`Memory.getDOMCounters`](https://chromedevtools.github.io/devtools-protocol/tot/Memory/#method-getDOMCounters)
and [`Runtime.getHeapUsage`](https://chromedevtools.github.io/devtools-protocol/tot/Runtime/#method-getHeapUsage).
The counts include nodes waiting for collection. Each view handled half
the previews. The values below are for **one** view, before its first
forced collection, except for the explicit periodic collection experiment.

| Test | Nodes at preview 2 | Nodes at 100 | Embedder heap at 100 (MiB) |
| --- | ---: | ---: | ---: |
| Replace the body on reuse | 516 | 24,918 | 17.76 |
| Pass the markup through the host call but skip the DOM assignment | 516 | 516 | 2.29 |
| Reassign identical markup, omit the marker | 513 | 24,817 | 17.41 |
| Keep both controls mounted and replace the body | 516 | 24,918 | 17.31 |
| Replace the body and collect each view every ten uses | 516 | 5,488 | 4.47 |

In the normal reuse run we cycled through 100 files for 240 previews.
At previews 239 and 240 each renderer had 59,778 nodes and about 41.6 MiB
of embedder heap before its own diagnostic
[`HeapProfiler.collectGarbage`](https://chromedevtools.github.io/devtools-protocol/tot/HeapProfiler/#method-collectGarbage)
call. Each dropped to 508 nodes and 0.62 MiB. Combined renderer private
memory fell from 171.7 MiB just before the first collection to 55.9 MiB
after both. GPU process memory stayed at 61.8 MiB across those samples.
The full-body `innerHTML` assignment creates collectible DOM trees even
when the markup stays identical. A permanent leak is unproven. There is
also overhead outside the DOM. With the assignment skipped, renderer
private memory still grew from 40.8 MiB at preview 2 to 63.2 MiB at 99.

## Scope and next experiment

The desktop probe used the same physical PC, runtime, app revision, x64
Release Native AOT settings, synthetic input and visible markers as the
desktop retest. A diagnostic copy called `PreviewService.ShowAsync` directly
without Explorer or the keyboard hook. It logged layout and attachment
events and sampled private bytes every 25 ms. WebView2 process IDs were
mapped to roles after marker detection. Unmatched children are in “other”.
Fixed pauses before requests were 45 ms for the short and mixed runs and
12 ms for the 100-file runs. The guest heap experiment used an 80 ms delay
after each switch and collected each view at the end of its run. Only the
periodic variant added intermediate collections.

Polling, extra instrumentation and direct requests change the timing.
These diagnostics explain costs within the preview path. They do not
replace the end-to-end acceptance test, prove absence of stale frames,
or explain the separate Escape shutdown observation.

Keep fresh controls for release. For a further trial, skip staging on
initialized controls and test a bounded renderer lifetime or incremental
updates to the existing document. Measure mixed peak memory and long
streaks separately. Skipping staging alone left both memory costs in place.
Forced collection was a diagnostic control only.

The [follow-up trials](CodeViewTrials.md) measure the three changes
individually and together.
