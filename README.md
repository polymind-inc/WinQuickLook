<p align="center">
  <img width="96" src="docs/icon.png" alt="">
</p>
<h1 align="center">WinQuickLook</h1>
<p align="center">
  Select a file in Windows File Explorer and press <kbd>Space</kbd> to preview it.
</p>
<p align="center">
  <a href="https://winquicklook.app/">Website</a> ·
  <a href="https://github.com/polymind-inc/WinQuickLook/releases">Release notes</a> ·
  <a href="CONTRIBUTING.md">Contributing</a>
</p>

<p align="center">
  <a href="https://github.com/polymind-inc/WinQuickLook/actions/workflows/build.yml" rel="nofollow"><img src="https://github.com/polymind-inc/WinQuickLook/workflows/Build/badge.svg" alt="Build" style="max-width: 100%;"></a>
  <a href="https://github.com/polymind-inc/WinQuickLook/actions/workflows/publish.yml" rel="nofollow"><img src="https://github.com/polymind-inc/WinQuickLook/workflows/Publish/badge.svg" alt="Publish" style="max-width: 100%;"></a>
  <a href="https://github.com/polymind-inc/WinQuickLook/stargazers" rel="nofollow"><img src="https://badgen.net/github/stars/polymind-inc/WinQuickLook" alt="Stargazers" style="max-width: 100%;"></a>
  <a href="https://github.com/polymind-inc/WinQuickLook/network/members" rel="nofollow"><img src="https://badgen.net/github/forks/polymind-inc/WinQuickLook" alt="Forks" style="max-width: 100%;"></a>
  <a href="https://github.com/polymind-inc/WinQuickLook/releases" rel="nofollow"><img src="https://badgen.net/github/release/polymind-inc/WinQuickLook" alt="Release" style="max-width: 100%;"></a>
  <a href="https://github.com/polymind-inc/WinQuickLook/blob/master/LICENSE"><img src="https://badgen.net/github/license/polymind-inc/WinQuickLook" alt="License" style="max-width: 100%;"></a>
</p>

## Install

WinQuickLook 4 requires **Windows 11 24H2 (build 26100) or later** on **x64 or ARM64**.
You don't need to install .NET separately. Earlier Store versions may have different requirements.

<a href="https://get.microsoft.com/installer/download/9njmtkk6jc0q?referrer=appbadge">
  <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200" alt="Get WinQuickLook from Microsoft Store">
</a>

You can also install the Store version with WinGet.

```powershell
winget install 9NJMTKK6JC0Q --source msstore
```

## Preview your first file

1. Launch **WinQuickLook** from Start. Its icon appears in the system tray.
2. Select one file in File Explorer or on the desktop and press <kbd>Space</kbd>.
3. With Explorer still in focus, use the arrow keys to browse files in the same preview window.
4. Press <kbd>Esc</kbd> to close the preview. To edit the file, use the **Open** button instead.

To try it with a sample, save [sunrise.svg](docs/sunrise.svg) to your PC and select it in Explorer.

### Keyboard shortcuts

| Where | Keys | Action |
| --- | --- | --- |
| Explorer or desktop | <kbd>Space</kbd> | Preview the selected item. Press again on the same item to close. |
| Explorer | Arrow keys | Preview the newly selected item. |
| Image or PDF preview | <kbd>Ctrl</kbd> + <kbd>+</kbd> / <kbd>Ctrl</kbd> + <kbd>−</kbd> | Zoom in or out. |
| Image or PDF preview | <kbd>Ctrl</kbd> + <kbd>0</kbd> | Fit to the window. |
| PDF preview | <kbd>Page Up</kbd> / <kbd>Page Down</kbd> | Go to the previous or next page. |
| CSV or TSV preview | <kbd>Tab</kbd>, then arrow keys | Move into the table and navigate between cells. |
| CSV or TSV cell | <kbd>Enter</kbd> | Read or copy the cell value, including lines hidden in the table. Press <kbd>Esc</kbd> to return. |
| Preview | <kbd>F11</kbd> | Toggle full screen. |
| Explorer or preview | <kbd>Esc</kbd> | Leave full screen first, then close the preview. |

Click inside the preview before using zoom, page navigation or full screen.
To change the theme or turn on **Start at sign-in** in the Store version,
right-click the tray icon and open **Settings**.

## What can I preview?

- **Images and PDFs** — Browse photos, animated GIFs, SVGs and PDF pages.
- **Text and code** — Read plain text, Markdown and HTML. Supported source files
  show syntax highlighting and line numbers. Text previews read up to 256 KiB.
- **CSV and TSV** — Read up to 40 rows and 12 columns as a table. Only complete
  rows within the first 256 KiB are shown. If parsing fails, you can read the original text.
- **Audio and video** — Playback starts when the preview appears. Use the controls to pause or seek.
- **ZIP archives** — Browse up to 64 files and folders as a tree with file sizes, without extracting anything.
- **Fonts and folders** — See sample text in a font or check a folder's item count
  and the names and sizes of up to 64 files and folders directly inside it.

Some media and image formats require a Windows codec. Office documents rely
on installed Windows preview handlers. If a preview is unavailable, you may
see file details instead.

## Common questions

**Why doesn't Space open a preview?** Check that WinQuickLook is running in the system tray.
Select a single file and make sure the file list has focus. While you rename
a file or type in the search box, Space inserts a space.

**How do I open a file in another app?** In the preview,
select the arrow beside **Open** and then **Choose another app…**.

## Contributing

[Report a bug](https://github.com/polymind-inc/WinQuickLook/issues/new?template=bug_report.yml),
[request a feature](https://github.com/polymind-inc/WinQuickLook/issues/new?template=feature_request.yml)
or read the [contributing guide](CONTRIBUTING.md) to build, test and submit changes.

## License

Copyright © 2015 Polymind Inc. Licensed under the [Apache License 2.0](LICENSE).
