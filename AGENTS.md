# WinQuickLook development

Work from the repository root in PowerShell 7 on Windows 11 24H2 or newer.
CI installs the .NET 11 SDK. Use the Windows 11 SDK (26100) and an explicit
x64 platform for local checks. The app also ships for ARM64.

When creating a branch, follow [Branch Naming](CONTRIBUTING.md#branch-naming).

## Stable releases

Follow [RELEASING.md](RELEASING.md) for a stable version. Use the requested
commit or freshly fetched `origin/master`. Prepare the verified Store package,
listing files and a **draft** GitHub Release. The maintainer handles Partner
Center manually. Wait for confirmation that the version is generally available
in the Microsoft Store before publishing the draft as Latest.

## Verification

- Run `./eng/Check.ps1` before handing off code changes. This is the x64 Release
  check used by CI. It leaves the lock files and source formatting intact.
- During script edits, `./eng/Check.ps1 -ScriptsOnly` runs the standalone
  checks without building. Add `-Icons` for SVG regeneration checks after
  installing the Python dependencies in [CONTRIBUTING.md](CONTRIBUTING.md).
- For a quick rerun after a successful build, use
  `dotnet test WinQuickLook.slnx -c Release -p:Platform=x64 --no-build`.
  Rebuild after edits. The solution uses Microsoft.Testing.Platform and xUnit v3.
- For changes to Explorer selection, keyboard hooks or window activation,
  use `./eng/Check.ps1 -Explorer` on an available interactive desktop. It sends
  real keystrokes. Close other instances first and leave input idle. Report
  which interactive checks were skipped if the desktop is in use.
  Add `-Gif` for playback, `-ShellPreview` for RTF or `-OfficeSamples <folder>`
  for Office headers and window reuse. Verify Office document contents manually.
  Release exercises Native AOT. Debug reuses the unpackaged resource build.
- For packaging or deployment changes, run `./eng/Build-Store.ps1 -Version 4.0.0`
  with the intended version. It generates a manifest under `artifacts/Store`
  and runs `eng/Test-Store.ps1` on the x64 and ARM64 bundle.

## Where to change behavior

Source paths below are relative to `src/WinQuickLook`. Tests live in
`tests/WinQuickLook.Tests`. Add a regression case near the affected behavior.

| Area | Implementation and invariants | Tests |
| --- | --- | --- |
| Explorer | `Services/KeyboardHookService`, `Shell/ExplorerService` and `Services/SelectionWatcher` feed `Services/WindowService`. Preserve rename input, foreground checks and window reuse. | `tests/ExplorerPreview.ps1`, `PreviewBoundsTests` |
| File routing | Register handlers in `WindowService.Previews`. The first successful handler wins. Keep specialized handlers ahead of fallbacks and check ambiguous extensions, directories and invalid files. | `BasicPreviewTests`, `AdvancedPreviewTests` |
| Selection changes | `Preview/PreviewService` publishes on the UI thread. A late result must be released even if the same path reopens. Keep the previous visual until replacement and release each `PreviewSession` once. | `PreviewServiceTests` |
| Text and web | Preserve bounded reads, multibyte boundaries and file sharing. Serve approved local assets through `Preview/HtmlAssets`. Keep the per-preview origin and request and byte limits. | `PreviewResourceTests`, `BasicPreviewTests`, `HtmlAssetsTests` |
| Native resources | Keep Shell work on the dedicated STA in `Shell/ShellDispatcher`. Preserve bounded tray shutdown in `App.ExitAsync` when a handler stalls. | `AdvancedPreviewTests`, `ShutdownTests` |

Use controlled completions (`TaskCompletionSource`) to reproduce ordering races.
For file lifetime tests, reopen the file with exclusive access after cleanup.
Keep the test project's separate app output and intermediate paths intact.
The test host has no MSIX identity.

## Desktop checks beyond the smoke test

Choose the checks relevant to the change and record the result.

- Switch rapidly from playing media to another file and back. Check that
  paused media stays paused and closing the preview stops playback.
- Move between monitors with different scaling. Check placement, tray flyout
  bounds and that switching applications leaves the preview behind the active app.
- With preview focus, check image and PDF zoom, PDF page navigation and F11.
  The first Escape leaves full screen and the next closes the preview.
- Exit from the tray with a preview open. Confirm the process exits and the
  file can be renamed or deleted.
