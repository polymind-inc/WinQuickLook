# Contributing to WinQuickLook

The [WinQuickLook project](src/WinQuickLook) uses .NET 11, WinUI 3 and Microsoft.UI.Reactor.
It targets Windows 11 24H2 (build 26100) or later on x64 and ARM64.

We welcome bug reports, feature requests, translations, documentation and code
changes. See the [Code of Conduct](CODE_OF_CONDUCT.md).

- [Report a bug or suggest a feature](#report-a-bug-or-suggest-a-feature)
- [Branch Naming](#branch-naming)
- [Build and test](#build-and-test)
- [Choose regression checks](#choose-regression-checks)
- [Measure preview performance](#measure-preview-performance)
- [Open a pull request](#open-a-pull-request)
- [Release a stable version](RELEASING.md)

## Report a bug or suggest a feature

Search [existing issues](https://github.com/polymind-inc/WinQuickLook/issues)
before [reporting a bug](https://github.com/polymind-inc/WinQuickLook/issues/new?template=bug_report.yml)
or [suggesting a feature](https://github.com/polymind-inc/WinQuickLook/issues/new?template=feature_request.yml).

- **Bugs** — Include the app version and install source, Windows build
  (`winver`) and architecture. Describe where you selected the file, its
  extension, the keys you pressed and what you saw. What did you expect?
  Does it happen every time?
- **Features** — Describe what you're trying to do and how you do it today.
  For a new file format, include the extension and what the preview should show.

If the problem depends on file contents, try to reproduce it with a small
sample you can share publicly. Check screenshots and recordings for private
file names, paths and document contents before posting.

## Branch Naming

Contributors and coding agents should create new work branches from `master`
using `<type>/<short-description>`. Choose the type by the main purpose of
the pull request.

| Type | Use for | Example |
| --- | --- | --- |
| `feat` | New features and enhancements | `feat/add-epub-preview` |
| `fix` | Bug fixes | `fix/restore-pdf-zoom` |
| `docs` | Documentation changes | `docs/update-store-guide` |
| `deps` | Dependency updates | `deps/update-windows-app-sdk` |
| `chore` | Refactoring, tests, CI and other maintenance | `chore/simplify-preview-tests` |

Use a short English description with only lowercase letters, digits and
hyphens. Put issue numbers in the pull request description. Do not use
tool or contributor prefixes such as `codex/` or `copilot/`.
Automated dependency update tools such as Dependabot may keep their
generated branch names.

## Build and test

Install the exact .NET 11 SDK version in [global.json](global.json) and
the Windows 11 SDK (26100). Open PowerShell 7 at the repository root and
run the same x64 Release checks as CI.

```powershell
./eng/Check.ps1
```

The script runs the standalone script tests, restores locked dependencies,
builds the solution, runs the .NET tests and verifies formatting. It then
switches to an unpackaged build without cleaning and checks the WinUI resource
index.

To try the app locally, exit any running instance from the tray. Under
`src/WinQuickLook/bin/SelfContained/x64/Release/`, open the target framework
folder and launch `win-x64/WinQuickLook.exe`.
Select a file in Explorer, press Space to preview it and Esc to close it.
Exit the app from the tray before rebuilding.

Use `./eng/Check.ps1 -Configuration Debug` for a Debug build. After a successful
Release build, you can rerun just the .NET tests with the command below.
Rebuild after editing the source or tests.

```powershell
dotnet test WinQuickLook.slnx -c Release -p:Platform=x64 --no-build
```

For a quick edit cycle on scripts, use `./eng/Check.ps1 -ScriptsOnly`. This
covers preview versions, simulated Store submissions (PowerShell 7.5+),
package validators, localization, Store logo margins and Explorer harness
helpers. It skips the .NET build, tests, formatting and WinUI resource
check. Neither the default check nor `-ScriptsOnly` sends keystrokes or
submits a package.

When updating the SDK, regenerate the NuGet lock files with
`dotnet restore WinQuickLook.slnx -p:Platform=x64 --force-evaluate` so the
Native AOT compiler and linker versions match.

## Choose regression checks

For a bug fix, add a test near the affected behavior. When possible, run it
before applying the fix to confirm it catches the problem. The .NET tests
use xUnit v3 and Microsoft.Testing.Platform.

| Change | What to check | Where to start |
| --- | --- | --- |
| File format support | Register specialized handlers before fallbacks in [WindowService.Previews](src/WinQuickLook/Services/WindowService.cs). Try a valid file, a malformed file and an ambiguous extension. | [BasicPreviewTests](tests/WinQuickLook.Tests/BasicPreviewTests.cs), [AdvancedPreviewTests](tests/WinQuickLook.Tests/AdvancedPreviewTests.cs) |
| Selection changes | Switch files while a preview loads, then reopen the original path. A late result must never replace the current preview. | [PreviewServiceTests](tests/WinQuickLook.Tests/PreviewServiceTests.cs) |
| Text and web previews | Check multibyte characters at the read limit and which local assets a preview can load. | [PreviewResourceTests](tests/WinQuickLook.Tests/PreviewResourceTests.cs), [HtmlAssetsTests](tests/WinQuickLook.Tests/HtmlAssetsTests.cs) |
| Explorer selection, keyboard hooks or window activation | Verify that Space inserts a space while renaming a file and that changing the selection reuses the preview window. | [Explorer checks](#explorer-checks) |
| Translations | Edit the locale's `Resources.resw` in [Strings](src/WinQuickLook/Strings). Match the keys and placeholders such as `{0}` in [en-US](src/WinQuickLook/Strings/en-US/Resources.resw). | [Localization.ps1](tests/Localization.ps1) via `./eng/Check.ps1 -ScriptsOnly` |
| Packaging or deployment | Verify the bundle for both x64 and ARM64. | [Microsoft Store packaging](#microsoft-store-packaging) |
| App icon | Regenerate the assets from the SVG and compare them with the checked-in files. | [Regenerate icon assets](#regenerate-icon-assets) |

See [AGENTS.md](AGENTS.md) for more cases, including file cleanup, media
playback and moving between monitors with different scaling.

## Measure preview performance

The [performance harness](tests/Performance/README.md) compares committed revisions
on the same x64 desktop. It instruments a separate Native AOT build under
`artifacts/Performance` and sends real keystrokes to Explorer. The default check
only tests the sample generator and reporting helpers.

## Open a pull request

Target `master` and fill in the [pull request template](.github/pull_request_template.md).
Link any related issues or prerequisite PRs. Explain what changes for users
and give reviewers a way to try it. For UI changes, a screenshot or short
recording can help.

Check off completed items with `[x]`. Remove inapplicable items from the
checklist. Leave failed or skipped checks unchecked and explain them under
**Verification**. For manual checks, include the steps, observed behavior,
Windows build, architecture and app configuration.

For example, a fix for stale previews might include the following details.

> **Summary**
>
> Prevent a slow preview from replacing the preview of a newly selected file.
>
> **Verification**
>
> `LateCompletionCannotReplaceOrResurrectPreview` now passes. Before the
> fix, a late result could replace the new preview for the same path.
> `./eng/Check.ps1` passed on Windows 11 build 26100, x64 Release.
> I pressed Space on a large PDF in Explorer, then selected a text file
> while the PDF was loading. The text stayed visible. I skipped `-Explorer`
> because the desktop was in use.
>
> **Checklist** (excerpt)
>
> - [x] `./eng/Check.ps1` passed
> - [ ] [Additional checks](#choose-regression-checks) passed

Report your actual results, including any relevant checks you couldn't run
and why. The [build workflow](.github/workflows/build.yml) skips draft PRs
and runs when you mark them ready for review.

## Explorer checks

To include the Explorer smoke test, exit WinQuickLook from the tray first.
The script publishes the unpackaged x64 Native AOT app under `artifacts/Explorer/Release`
and sends keystrokes to a temporary Explorer window. Install the Visual Studio
Desktop development with C++ workload for native publishing. Use
`-Configuration Debug -Explorer` to reuse the managed build from the WinUI
resource check. Leave the x64 desktop unlocked and the keyboard and mouse
idle until the test finishes.

```powershell
./eng/Check.ps1 -Explorer
```

Add `-Gif` for playback and looping, or `-ShellPreview` for the RTF preview
header, resizing and fallback with a locked file. Combine them to share
one build and window.
With Office installed, `-OfficeSamples` also enables the Shell checks. Supply
a folder containing `sample.docx`, `sample.xlsx` and `sample.pptx` with
distinct content. Automation checks headers and window reuse. Manually
confirm the document contents change when navigating in both directions.

```powershell
./eng/Check.ps1 -Explorer -Gif -ShellPreview
./eng/Check.ps1 -Explorer -OfficeSamples C:\Samples
```

To repeat the desktop checks without rebuilding unchanged sources, run
`./tests/ExplorerPreview.ps1 -Executable ./artifacts/Explorer/Release/WinQuickLook.exe`.
Omit `-Executable` for the last unpackaged Debug build. The same optional
GIF, Shell and Office switches work on both builds.

## Microsoft Store listing

Maintain the release notes for each tag in
[GitHub Releases](https://github.com/polymind-inc/WinQuickLook/releases).
See the [Store listing guide](store/README.md) for localized `WhatsNew`
highlights, screenshot capture and Partner Center imports.

```powershell
./store/scripts/Build-Listing.ps1
```

## Microsoft Store packaging

Run `./eng/Build-Store.ps1 -Version 4.0.0` with the intended three-part release
version. The script generates a separate manifest and writes the verified
`.msixupload` under `artifacts/Store/<version>/`. Store and preview packages
use Native AOT and require the MSVC build tools for both x64 and ARM64.
Windows App Runtime is a package dependency for the Store build.

For an upgrade check, run [InstalledPackage.ps1](tests/InstalledPackage.ps1)
with `-Stage Baseline` on 3.11.11 and `-Stage Candidate` after installing the
signed Store build in place. Run each check after sign-in and before launching
the app manually. Add `-ExpectedInstances 1` if startup was enabled.

### Submit a stable release manually

Follow the [stable release checklist](RELEASING.md) from the tag through
Store distribution. The maintainer submits the package in Partner Center.
Keep the GitHub Release in draft until the version is generally available
in the Microsoft Store. Pre-release tags still produce unsigned packages
for a draft GitHub pre-release.

## Regenerate icon assets

Edit [eng/Icon.svg](eng/Icon.svg) to change the artwork. The generator renders
the SVG with resvg and uses Pillow to create the package logos, `Icon.ico`
and `docs/icon.png`. Run these commands from the repository root.

```powershell
python -m pip install Pillow==13.0.0 resvg-py==0.6.0
python ./eng/Build-Icons.py
```

Run `./eng/Check.ps1 -ScriptsOnly -Icons` to include a byte-for-byte comparison
with icons regenerated in a temporary directory. The same `-Icons` switch
works with the full check. To run only the comparison, use `python ./tests/Icons.py`.
