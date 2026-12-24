<p align="center">
  <img width="128" align="center" src="docs/icon.png">
</p>
<h1 align="center">
  WinQuickLook
</h1>
<p align="center">
  <strong>Bring macOS Quick Look to Windows</strong>
</p>
<p align="center">
  Preview files instantly with a single keystroke—no need to open applications
</p>

<p align="center">
  <a href="https://github.com/polymind-inc/WinQuickLook/actions/workflows/build.yml" rel="nofollow"><img src="https://github.com/polymind-inc/WinQuickLook/workflows/Build/badge.svg" alt="Build" style="max-width: 100%;"></a>
  <a href="https://github.com/polymind-inc/WinQuickLook/actions/workflows/publish.yml" rel="nofollow"><img src="https://github.com/polymind-inc/WinQuickLook/workflows/Publish/badge.svg" alt="Build" style="max-width: 100%;"></a>
  <a href="https://github.com/polymind-inc/WinQuickLook/stargazers" rel="nofollow"><img src="https://badgen.net/github/stars/polymind-inc/WinQuickLook" alt="Stargazers" style="max-width: 100%;"></a>
  <a href="https://github.com/polymind-inc/WinQuickLook/network/members" rel="nofollow"><img src="https://badgen.net/github/forks/polymind-inc/WinQuickLook" alt="Forks" style="max-width: 100%;"></a>
  <a href="https://www.microsoft.com/store/apps/9njmtkk6jc0q" rel="nofollow"><img src="https://badgen.net/github/release/polymind-inc/WinQuickLook" alt="Release" style="max-width: 100%;"></a>
  <a href="https://github.com/polymind-inc/WinQuickLook/blob/master/LICENSE"><img src="https://badgen.net/github/license/polymind-inc/WinQuickLook" alt="License" style="max-width: 100%;"></a>
</p>

---

## ✨ Overview

WinQuickLook is a fast, lightweight file previewer for Windows that brings the beloved macOS Quick Look experience to your PC. Simply select a file in File Explorer and press <kbd>Space</kbd> to instantly preview it—no waiting for applications to launch.

Perfect for quickly browsing through documents, images, videos, and more without the hassle of opening full applications.

## 🎯 Features

- **⚡ Lightning Fast** - Instant file previews without opening heavy applications
- **🎨 Wide Format Support** - Preview images, documents, videos, audio files, and more
- **⌨️ Simple Keyboard Shortcut** - Just press <kbd>Space</kbd> to preview, <kbd>Esc</kbd> to close
- **🪶 Lightweight** - Minimal resource usage, runs quietly in the background
- **🎨 Modern UI** - Clean, intuitive interface that fits seamlessly with Windows
- **🔄 Seamless Integration** - Works directly with Windows File Explorer

## 📦 Installation

### Option 1: Microsoft Store (Recommended)

Get the app directly from the Microsoft Store for automatic updates:

<a href="https://get.microsoft.com/installer/download/9njmtkk6jc0q?referrer=appbadge" target="_self" >
	<img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200"/>
</a>

### Option 2: WinGet

Install via command line using Windows Package Manager:

```bash
winget install 9NJMTKK6JC0Q --source msstore
```

or

```bash
winget install WinQuickLook --source msstore
```

## 🚀 Quick Start

1. **Install & Launch** - Download WinQuickLook and launch the application
2. **Browse Files** - Open any folder in Windows File Explorer
3. **Select a File** - Click on any file you want to preview
4. **Press <kbd>Space</kbd>** - Instantly preview the file content
5. **Press <kbd>Esc</kbd>** - Close the preview and continue browsing

That's it! WinQuickLook will run in the background, ready whenever you need it.

## 💡 Use Cases

- **Quick Document Review** - Scan through multiple documents without opening Word, PDF readers, etc.
- **Image Browsing** - Preview photos instantly while organizing your photo library
- **Code Review** - Quickly check source code files without launching your IDE
- **Media Preview** - Check video or audio content before opening in a full media player
- **File Management** - Verify file contents while cleaning up folders

## WinUI 3 development build

The new [WinQuickLook project](src/WinQuickLook) uses .NET 11, WinUI 3 and Microsoft.UI.Reactor.
It targets Windows 11 24H2 (build 26100) or later on x64 and ARM64. The Store listing
may still offer an earlier version with different system requirements.

Press **Space** in Explorer, then use the arrow keys to preview other files in the
same window. Press **Space** again or **Esc** to close it. The palette menu switches
between system, light and dark themes for this session.

With focus in the preview, use **Ctrl + Plus** and **Ctrl + Minus** to zoom images
and PDFs, **Ctrl + 0** to fit, and **Page Up** or **Page Down** to navigate PDFs.
**F11** switches full screen on or off. **Esc** leaves full screen first.

### Build and test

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

### Microsoft Store packaging

Run `./eng/Build-Store.ps1 -Version 4.0.0` with the intended three-part release
version. The script generates a separate manifest and writes the verified
`.msixupload` under `artifacts/Store/<version>/`. Store and preview packages
use Native AOT and require the MSVC build tools for both x64 and ARM64.
Windows App Runtime is a package dependency for the Store build.

### Publishing to the Microsoft Store

Pushing a stable tag such as `v4.0.0` to this repository starts a **production
submission** for the paid WinQuickLook listing (`9NJMTKK6JC0Q`). Complete install,
upgrade, startup and preview checks on both architectures before tagging a
reviewed commit. The Publish workflow tests, builds and verifies the bundle,
then submits it directly from the same Windows runner. The Store publishes it
automatically after certification. GitHub Actions success means the Store
accepted the submission for processing. Track certification in Partner Center.

Stable packages are never uploaded as Actions artifacts or GitHub release assets.
Tags such as `v4.0.0-rc2` still create a draft GitHub pre-release with unsigned
preview packages under a separate identity.

Configure once before pushing a stable tag.

1. Protect release tags with a repository ruleset. Create a GitHub environment
   named `microsoft-store` and restrict deployments to release tags (for example,
   a tags-only rule for `v*.*.*`). Limit tag creation and updates to trusted
   release maintainers. Any job allowed into this environment can request its
   identity token.
2. [Link a Microsoft Entra application to Partner Center](https://learn.microsoft.com/windows/uwp/monetize/create-and-manage-submissions-using-windows-store-services)
   with the Manager role for the submission API.
3. Add a [federated credential](https://learn.microsoft.com/entra/workload-id/workload-identity-federation-create-trust-github)
   to the app for the GitHub environment. Use issuer
   `https://token.actions.githubusercontent.com`, audience `api://AzureADTokenExchange`
   and the repository's [OIDC subject](https://docs.github.com/en/actions/reference/security/oidc).
   The name-based subject is `repo:polymind-inc/WinQuickLook:environment:microsoft-store`.
   Include the owner and repository IDs if immutable subjects are enabled.
4. Set `STORE_TENANT_ID` and `STORE_CLIENT_ID` as environment **variables** using
   the directory and application (client) IDs. No client secret is needed.

The [submission API](https://learn.microsoft.com/windows/uwp/monetize/manage-app-submissions)
clones the current listing. The publisher (PowerShell 7.5+) keeps existing
packages for older devices and checks the paid price tier, regional pricing
and trial settings before committing. It stops if a submission is pending,
the version is stale or pricing cannot be verified (including a `Base` price).
Check Partner Center before retrying. The workflow never deletes a draft.
If the API cannot represent the current pricing, submit the locally verified
package in Partner Center to preserve it.

## 🤝 Contributing

We welcome contributions! Whether it's bug reports, feature requests, or code contributions, we appreciate your help in making WinQuickLook better.

- **Report Issues** - [GitHub Issues](https://github.com/polymind-inc/WinQuickLook/issues)
- **Feature Requests** - Share your ideas for new features
- **Pull Requests** - Contribute code improvements

## 📄 License

This project is licensed under the [Apache License 2.0](https://github.com/polymind-inc/WinQuickLook/blob/master/LICENSE)

## ⭐ Show Your Support

If you find WinQuickLook useful, please consider:
- ⭐ Starring this repository
- 🐦 Sharing with your friends and colleagues
- 💬 Leaving a review on the Microsoft Store
