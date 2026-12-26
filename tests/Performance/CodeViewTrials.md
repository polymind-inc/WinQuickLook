# Three follow-up experiments for #421

These are isolated builds of the working changes on `3f75c4b`. The
[investigation](Investigation.md) identified extra layout work, collectible
DOM nodes and a higher GPU process peak. We tested three changes.

1. **Skip staging.** Initialize each WebView2 in the original staging grid.
   On reuse, update the detached control and attach it only at display time.
2. **Patch the DOM.** Walk the generated code markup and existing child nodes
   in order. Reuse matching text and element nodes, update text and classes,
   replace mismatched nodes and remove surplus children. The prototype
   recognizes only the formatter's limited markup. HTML, Markdown and font
   previews continue to use fresh controls.
3. **Limit each control to three displays.** Count the initial display and
   two reuses. Retire the control after detachment, without prewarming.
   Two alternating controls cover six consecutive files before replacement.

## Direct code switches on the physical desktop

One diagnostic run per row used 100 numbered C# files, a 12 ms pause before
each request, the same visible marker and a new process per variant. Times
are request-to-marker milliseconds for files 3–100. Memory is combined
peak private MiB across all 100 files, sampled every 25 ms. This isolates
the preview path from Explorer and the keyboard hook. The single runs
are exploratory. The separate Explorer comparison determines adoption.

| Variant in run order | Reuses | Median | p95 | Peak MiB |
| --- | ---: | ---: | ---: | ---: |
| Previous reuse candidate | 98 | 112.13 | 143.46 | 367.08 |
| Skip staging only | 98 | 80.71 | 126.79 | 368.82 |
| Patch only | 98 | 111.28 | 143.29 | 346.02 |
| Limit only | 66 | 127.64 | 200.53 | 319.86 |
| All three | 66 | 85.57 | 179.73 | 317.76 |
| Fresh controls | 0 | 171.47 | 203.23 | 284.09 |

Skipping staging gave the lowest latency. The cap reduced memory growth
but required 34 initializations, increasing tail latency. With all three
changes, median renderer private bytes near marker detection went from
43.7 MiB in files 3–10 to 41.8 MiB in files 91–100. With the previous
candidate the corresponding figures were 44.5 and 96.3 MiB. At the
combined peak the GPU process still used 109.7 MiB with all three changes
versus 80.2 MiB with fresh controls. These are process private bytes,
not a measure of video memory.

## DOM checks in Windows Sandbox

The validation process switched among 100 inputs covering C#, XML, JSON,
ASPX, Python, JavaScript, CSS and XAML. All 98 updates after the first two
views matched the body parsed from the new markup using `DOMParser` and
`isEqualNode`. This test does not cover every ColorCode language or arbitrary
file content. The validation parser was disabled for performance runs.

Separate 100-file C# runs sampled the active view's DOM after each of
the first two switches and at the end of each group of ten. Node counts
at file 100 were 24,918 for the previous candidate, 516 with patching,
1,014 with the cap and 516 with all three. No forced collection was used.
The C# benchmark files share most of their structure. Replacing unrelated
files can require more node allocation.

## Explorer comparison on 2026-12-26

We compared fresh controls and the three changes together on the same
Windows 11 desktop (26300.10253, i7-14700, 63.8 GiB, WebView2 159.0.4402.78).
Both directories contained the same x64 Release Native AOT executable.
The diagnostic process selected its policy at startup. The completed
comparison used one combined smoke check, then three runs per policy,
fresh first, using the [#420 workload and decision rule](README.md).
Setup attempts without a focused Explorer window or complete timing probes
were discarded before this comparison. Each row reports medians across
runs. Each policy displayed 300 native and 300 mixed files.

| Metric | Fresh | All three |
| --- | ---: | ---: |
| Eligible code median (ms) | 189.86 | 125.08 |
| Eligible code p95 (ms) | 249.80 | 157.03 |
| Mixed first / second (ms) | 461.71 / 186.51 | 448.86 / 187.14 |
| Mixed subsequent median / p95 (ms) | 189.32 / 249.36 | 154.02 / 217.79 |
| Mixed held key (ms) | 68.53 | 66.52 |
| Native first / second (ms) | 116.74 / 56.14 | 125.41 / 79.01 |
| Native subsequent median / p95 (ms) | 63.45 / 86.05 | 64.73 / 89.49 |
| Native held key (ms) | 65.70 | 66.43 |
| Native active CPU (s) | 2.16 | 2.08 |
| Mixed active CPU (s) | 17.50 | 12.44 |
| Mixed peak private (MiB) | 289.07 | 323.21 |
| Mixed private after close (MiB) | 104.02 | 104.70 |
| Mixed app handles after close | 1,515 | 1,298 |

The code medians were 189.861, 217.043 and 189.196 ms fresh versus
124.906, 125.077 and 125.083 ms combined. The 64.784 ms improvement
exceeded both the fresh range of 27.847 ms and the 9.493 ms five-percent
threshold. Every eligible switch reused a control (114 of 114), with
zero other hits. The mixed workload has at most six consecutive code
files, so the cap costs no hits here. The 100-file streak above shows the
cost of retirement in a longer sequence.

Mixed peak private memory increased by 34.14 MiB (11.8%), above the
14.45 MiB allowance. Every combined peak (321.79–326.05 MiB) exceeded
every fresh peak (286.49–289.32 MiB). The three combined peaks occurred
at indices 92, 92 and 72, the fifth file of a six-code streak, before
the first control retired. Process roles were measured in the direct
experiment only.

Idle CPU stayed at zero at counter resolution. The combined smoke check
passed rapid reversal, marker, Escape and exclusive file checks. All
combined sequences had zero children four seconds after hiding. Six
children remained ten seconds after hiding in the last fresh mixed run.
These observations do not establish a fix for the intermittent shutdown
behavior.

## Decision

The combined candidate meets the switching-time target. Fresh controls
remain the release recommendation because of the repeatable peak memory
increase. The strongest isolated latency change was skipping staging.
The cap contained renderer growth but increased p95 on long runs. The
follow-up [GPU process investigation](GpuMemory.md) compares two fully
sized views with a single active view. No policy was enabled in the
product by this experiment.
