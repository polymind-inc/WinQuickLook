# WinQuickLook Microsoft Store listing

Run the commands below in PowerShell 7 from the repository root.
For MSIX packaging and submission, see [Microsoft Store packaging](../CONTRIBUTING.md#microsoft-store-packaging).

## Build the import folder

Edit [one JSON file per language](listings/) for the short description,
description paragraphs, Store highlights, features, search terms and screenshot captions.
The order in [scenes.json](screenshots/scenes.json) determines the desktop
gallery order. Each ID links a captured file to the same caption in every language.

Keep the version history in [GitHub Releases](https://github.com/polymind-inc/WinQuickLook/releases).
Update `WhatsNew` in each language when there is a change worth highlighting
on the Store page. Patch releases can reuse the same text. Like `Description`,
`WhatsNew` is an array of paragraphs. The generator separates them with a
blank line and writes the result to Partner Center's `ReleaseNotes` field
(1,500 characters maximum).

Use PowerShell 7 and the Sandbox setup below to build the app, capture all
languages and generate the import folder in one run. The default
[CSV template](listing-template.csv) keeps the Partner Center field
names, IDs, types and language columns. It contains no listing text or asset
URLs. Import only the generated folder. Never import the blank template.

```powershell
./store/scripts/Build-Listing.ps1
```

**If Partner Center has trailers, use a current full export.** Importing the
blank trailer fields in a template-based build can remove existing trailers.
The generator cannot see the live listing. It warns before capture and again
after generation if there are no trailer URLs in the input. Use
`-WarningAction Stop` to stop at the first warning in unattended builds.

```powershell
./store/scripts/Build-Listing.ps1 -ExportCsv C:\Downloads\listingData.csv
```

Use the same option to carry forward shared defaults. Keep raw exports outside Git.
When Partner Center changes its fields or the app adds a language, compare
a fresh export with the template. Update the headers and field metadata,
keeping the default and language cells blank.

Use `-Wallpaper`, `-Video` and `-NoBuild` as described below. Without a video,
Markdown and code occupy slots 3 and 4. For text edits, reuse the complete
output of a previous all-language capture, including its completion markers.

```powershell
./store/scripts/Build-Listing.ps1 -Screenshots ./artifacts/StoreScreenshots/<run-id>/Output
```

Each run creates a new `artifacts/StoreListing/<run-id>/WinQuickLook` folder.
It contains one UTF-8 CSV, a shared `super-hero.png` and one screenshot folder
per language. Choose **Import folder** in
[Partner Center](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/import-and-export-store-listings)
and select **WinQuickLook**. Keep that folder name because the CSV paths
include it. The adjacent ZIP is for transfer. Extract it before importing.

The script keeps the field metadata and trailer rows. The JSON lists replace
all 20 feature slots and 7 search term slots for every language. Unused slots
have empty cells and an empty shared default so a removed item cannot reappear.
An explicit empty array clears that list. The script omits unrelated rows.
Review surplus screenshot slots in Partner Center if an older listing had more
images. A full export allows the script to warn about those slots.
The command does not upload assets or submit a release.

## Capture screenshots

Use an x64 Windows 11 24H2 or later host with Windows Sandbox enabled, its
`wsb.exe` command installed and the same Native AOT prerequisites as the
[Explorer checks](../CONTRIBUTING.md#explorer-checks).

```powershell
./store/scripts/Capture-Screenshots.ps1
./store/scripts/Capture-Screenshots.ps1 -AllLanguages
./store/scripts/Capture-Screenshots.ps1 -NoBuild -Language ja-JP,en-US
./store/scripts/Capture-Screenshots.ps1 -NoBuild -Theme Dark -Wallpaper C:\Samples\Dusk.jpg
./store/scripts/Capture-Screenshots.ps1 -NoBuild -Video C:\Samples\Crossing.mp4
```

The first command publishes the unpackaged x64 Release app. Use `-NoBuild`
only while the app sources are unchanged. A new guest opens for each run.
Leave its window visible, at a fixed size and without input until it closes.
Only the guest sends keys and captures pixels. The script disables networking,
clipboard sharing and microphone input. It maps the staged input read-only
and gives the guest write access only to that run's output folder.
Use `-PrepareOnly` to inspect the generated configuration without starting a VM.

By default, capture uses the guest's current language. Use `-AllLanguages`
to capture every locale under `src/WinQuickLook/Strings` in a single guest,
or `-Language` to capture a subset in the order given. Each locale gets its
own `Output/<locale>/` directory and a `complete.txt` with the layout and size.
The guest switches its language list, display language override and regional
format before launching WinQuickLook. UI Automation checks the full-screen
button against that locale's resources before saving each screenshot.
The sample files and their contents stay the same across languages.

Every shot centres the preview over a temporary wallpaper. Explorer handles
file selection and keyboard input behind the wallpaper, keeping Explorer,
desktop icons and the taskbar out of the frame in every language. No extra
Windows language packs are needed.

The default uses light colours for the SVG, PDF and Markdown and dark colours
for code and optional video. Override with `-Theme Light` or `-Theme Dark`.
Theme names are case insensitive. Keep captions suitable for either theme.
A custom PNG
or JPEG fills the canvas with a centred crop. Supply a local, rights-cleared
16:9 MP4 with a clear opening shot for the optional fifth screenshot.

New and reused PNGs must pass chunk length, checksum, end marker and image
size checks before packaging. Check `artifacts/StoreScreenshots/<run-id>/Output` for the
intended UI language, sample content, clipping and overlays before uploading.
The 16:9 capture uses native pixels up to 1920 × 1080 and needs at least
1376 × 774 usable pixels above the taskbar. If capture fails, check
`capture.log` and `error.txt`.
Each run retains a copy of the app and any supplied media under its run ID.

## Maintain the assets

- [Sample files](screenshots/samples/) are staged in the guest. The sunrise SVG
  is a snapshot of the [website sample](../docs/sunrise.svg). Changes to the
  public download do not change existing screenshot inputs.
- [Super Hero Art](artwork/super-hero.svg) is the editable source for the
  [promotional PNG](artwork/super-hero.png). Update both files when changing
  the artwork. The build validates the PNG (1920 × 1080 or 3840 × 2160)
  and includes it once. Every language uses `WinQuickLook/super-hero.png`
  in the `PromoImage1920x1080` row, including when using `-ExportCsv`.
  This image does not occupy a screenshot slot. After import, check the
  [16:9 Super Hero Art](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/screenshots-and-images)
  section of the listing.
- The guest uses the [shared Explorer helpers](../tests/ExplorerHelpers.ps1).
  The supported languages come from the [app resources](../src/WinQuickLook/Strings/).
- Run `./eng/Check.ps1 -ScriptsOnly` to check the listing and Sandbox configuration
  without starting a guest. Keep generated files under `artifacts/` outside Git.
