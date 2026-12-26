# Contributing to WinQuickLook

The [WinQuickLook project](src/WinQuickLook) uses .NET 11, WinUI 3 and Microsoft.UI.Reactor.
It targets Windows 11 24H2 (build 26100) or later on x64 and ARM64.

We welcome pull requests. See the [Code of Conduct](CODE_OF_CONDUCT.md).

## Issues and pull requests

Search [existing issues](https://github.com/polymind-inc/WinQuickLook/issues)
before [reporting a bug](https://github.com/polymind-inc/WinQuickLook/issues/new?template=bug_report.yml)
or [suggesting a feature](https://github.com/polymind-inc/WinQuickLook/issues/new?template=feature_request.yml).
Use a sample file you can share publicly if the problem depends on its contents.

In the [pull request template](.github/pull_request_template.md), describe
the change, link any related issue and list the checks you ran. For a bug fix,
add a regression test near the affected behavior. Mention any relevant checks
you couldn't run and why.

## Build and test

Use Windows with the .NET 11 SDK specified in [global.json](global.json),
the Windows 11 SDK (26100) and PowerShell 7. When updating the SDK, regenerate
the NuGet lock files with `dotnet restore WinQuickLook.slnx -p:Platform=x64 --force-evaluate`
so the Native AOT compiler and linker versions match.
Run the same x64 Release checks as CI from the repository root. The script
runs the standalone script tests, restores locked dependencies, builds the
solution, runs the .NET tests and verifies formatting. It then switches to
an unpackaged build without cleaning and checks the WinUI resource index.
Use `-Configuration Debug` for a Debug build. See [AGENTS.md](AGENTS.md)
for regression checks by area.

```powershell
./eng/Check.ps1
```

For a quick edit cycle on scripts, use `./eng/Check.ps1 -ScriptsOnly`. This
covers preview versions, simulated Store submissions (PowerShell 7.5+),
package validators, localization, Store logo margins and Explorer harness
helpers. It skips the .NET build, tests, formatting and WinUI resource
check. Neither mode sends
keystrokes or submits a package.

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
