# How often should one code WebView2 be replaced?

**Keep 24 displays as a bounded candidate for further testing.** It
reduced slow switches compared with six and contained renderer growth
in the 600-file test. Unlimited reuse gave the lowest 100-file GPU and
combined peaks among the reuse variants, but the renderer continued
to grow on changing inputs. No product policy changed.

## Consecutive C# previews

The [GPU process investigation](GpuMemory.md) found that memory rose
when a single mounted WebView2 was replaced after six displays. This
experiment varies that limit while keeping the same in-place DOM update.
Each run opens 100 numbered C# files with the same 32 lines of code.
The limit counts the initial display. The unlimited policy retires the
view on leaving code or closing the preview.

| Policy | Views created | Median ms | p95 ms | CPU s | GPU MiB | Total MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Fresh per file | 100 | 158.36 | 202.56 | 14.44 | 81.57 | 285.09 |
| Replace after 6 | 17 | 51.73 | 158.30 | 3.47 | 96.40 | 299.36 |
| Replace after 24 | 5 | 50.90 | 86.59 | 2.22 | 94.39 | 297.55 |
| Unlimited within the sequence | 1 | 51.24 | 67.95 | 1.47 | 74.88 | 275.54 |

Skipping scheduled replacements cut p95 by 57% relative to replacing
after six. Median latency changed by less than 1 ms. With 24 displays,
only four replacements fell within the 98 timed requests. The p95 can
therefore miss every replacement. Those 12 replacements had a pooled
median of 152.33 ms, versus 50.66 ms for hits among the timed requests.
The combined peak occurred on a replacement in all three runs at that limit.

With no limit, GPU private bytes stayed near 74–75 MiB. Renderer private
bytes rose from 27.46 to 44.28 MiB (median at markers 3–10 and 91–100).
All three combined peaks occurred at file 99 or 100. The 100-file result
alone cannot establish a sustainable memory bound.

## Mixed previews

The [#420 mixed sequence](README.md) includes 60 C# files in 11 groups
of up to six. All three limits therefore produce the same replacement
schedule. We measured only the unlimited variant against fresh controls.

| Policy | Reuses | Median ms | p95 ms | CPU s | GPU MiB | Total MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Fresh per file | 0 | 159.50 | 188.55 | 17.48 | 76.56 | 288.32 |
| One per code sequence | 49 | 49.62 | 67.80 | 10.56 | 94.52 | 300.86 |

Combined peak private bytes increased 4.3% over fresh. Each reuse peak
occurred while switching from C# to Markdown, at zero-based indices 84,
94 and 84. Increasing the limit cannot help this transition. The GPU
process still reached a higher peak than with fresh views.

## Changing C# structure

Four synthetic layouts alternate class declarations, comments,
expressions and string assignments over 32, 40, 48 and 36 lines.
This forces the patcher to replace more nodes. These files still use
one language and a narrow range of sizes.

| Limit | Median ms | p95 ms | GPU MiB | Total MiB | Renderer MiB early / late |
| --- | ---: | ---: | ---: | ---: | ---: |
| 6 | 53.28 | 158.03 | 102.70 | 305.03 | 24.27 / 23.25 |
| 24 | 50.60 | 84.08 | 98.23 | 309.48 | 25.14 / 30.52 |
| Unlimited | 50.46 | 67.41 | 77.12 | 289.71 | 24.27 / 53.34 |

## Longer sequences in Windows Sandbox

One run per policy and workload opened 600 numbered files. The probe
sampled the renderer processes and DOM counters 75 ms after completion
for files 1 and 2 and the last two files of each ten. Each interval below
shows median renderer private MiB at the sampled points. The maximum
is the largest of 122 samples. No forced collection was requested.

| Structure and limit | 1–20 | 81–100 | 281–300 | 581–600 | Max |
| --- | ---: | ---: | ---: | ---: | ---: |
| Repeated, unlimited | 24.91 | 40.75 | 82.80 | 70.47 | 88.33 |
| Varied, unlimited | 26.70 | 52.57 | 97.75 | 115.67 | 115.67 |
| Varied, 24 | 28.40 | 25.53 | 23.59 | 28.57 | 32.20 |

The repeated case fell from 88.33 MiB at file 330 to 41.63 MiB at
file 339 without replacing the control. With varied input, the DOM count
peaked at 36,228 nodes and later fell to 4,276 at file 600, when renderer
memory was still at its sampled maximum. DOM counts alone cannot explain
the retained bytes. With 24 displays the probe saw at most 3,708 nodes
and all 25 controls logged a close.

Guest graphics and sampling differ from the desktop. The guest test
checks long-run renderer behavior and can miss short replacement spikes.
Before adopting a limit, test longer runs on hardware with real-world
files, preserve the prior visual on cancellation or failure and repeat
the [Explorer comparison](README.md).

## Desktop method

On 2026-12-26 the same Windows 11 desktop and WebView2 159.0.4402.78
ran one isolated x64 Release Native AOT binary. The driver changed the
limit at startup. It started a new process for each run and waited 12 ms
before each request. Run order varied across passes. Every initialized
control logged a close, all 2,400 expected markers appeared and the
observed reuse pattern matched the selected policy throughout.

- The tables report medians of per-run statistics across three runs for
  standard and mixed inputs and two for varying structure. Timing covers
  request to visible marker for the third and later C# files in each group,
  including replacements (98 requests per code run and 38 per mixed run).
  The p95 uses nearest rank. See the [direct method](GpuMemory.md) for
  details of marker detection and process attribution.
- CPU seconds cover the app and descendants over all 100 requests. GPU
  and total report separate peaks in private MiB sampled at a target
  interval of 25 ms. Total includes the app and all children. GPU refers
  to the WebView2 GPU process. The measurement does not include a VRAM
  counter. Renderer values use samples nearest the visible markers.
- These are direct calls to the preview service. The measurements exclude
  Explorer input and debounce. The diagnostic build has no protection
  against an in-place DOM update becoming visible after cancellation.
  This test does not exercise interrupted requests or rollback.
