# Contributing to WinQuickLook

The [WinQuickLook project](src/WinQuickLook) uses .NET 11, WinUI 3 and Microsoft.UI.Reactor.
It targets Windows 11 24H2 (build 26100) or later on x64 and ARM64.

We welcome pull requests. See the [Code of Conduct](CODE_OF_CONDUCT.md).

## Build and test

Use Windows with the .NET 11 SDK specified in [global.json](global.json),
the Windows 11 SDK (26100) and PowerShell 7. When updating the SDK, regenerate
the NuGet lock files with `dotnet restore WinQuickLook.slnx -p:Platform=x64 --force-evaluate`
so the Native AOT compiler and linker versions match.
Run the same x64 Release checks as CI from the repository root. This restores
locked dependencies, builds the solution, runs tests and verifies formatting.
It also checks that switching to an unpackaged build without cleaning includes
the WinUI resources in the app's resource index.
Use `-Configuration Debug` for a Debug build. See [AGENTS.md](AGENTS.md) for
regression checks by area.

```powershell
./eng/Check.ps1
```

To include the Explorer smoke test, exit WinQuickLook from the tray first.
The script publishes the unpackaged x64 Native AOT app under `artifacts/Explorer/Release`
and sends keystrokes to a temporary Explorer window. Install the Visual Studio
Desktop development with C++ workload for native publishing. Use
`-Configuration Debug -Explorer` to test a managed Debug build. Leave the x64
desktop unlocked and the keyboard and mouse idle until the test finishes.

```powershell
./eng/Check.ps1 -Explorer
```

## Microsoft Store packaging

Run `./eng/Build-Store.ps1 -Version 4.0.0` with the intended three-part release
version. The script generates a separate manifest and writes the verified
`.msixupload` under `artifacts/Store/<version>/`. Store and preview packages
use Native AOT and require the MSVC build tools for both x64 and ARM64.
Windows App Runtime is a package dependency for the Store build.

## Regenerate icon assets

Edit [eng/Icon.svg](eng/Icon.svg) to change the artwork. The generator renders
the SVG with resvg and uses Pillow to create the package logos, `Icon.ico`
and `docs/icon.png`. Run these commands from the repository root.

```powershell
python -m pip install Pillow==13.0.0 resvg-py==0.6.0
python ./eng/Build-Icons.py
```

Run `python ./tests/Icons.py` to regenerate the icons in a temporary directory
and compare them with the checked-in files.
