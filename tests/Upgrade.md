# Packaged installation and upgrade checks

Use a signed Store candidate on Windows 11 24H2 or later. The unsigned
`WinQuickLook.Preview` packages use a separate identity and cannot upgrade
the Store app. Exit any running Preview or unpackaged instance first.

The x64 and ARM64 Store packages use .NET 11 Native AOT. No separate .NET
installation is required. The Windows App Runtime is still a Store dependency.
`./eng/Build-Store.ps1 -Version 4.0.0` checks both native executables,
the startup task and the runtime requirements when building the bundle.

Record the exact OS build, package versions and Windows App Runtime version
for each run in issue #368.
Use separate test accounts or snapshots so a clean install has no prior app state.

| CPU | Starting state | After sign-in | Result |
| --- | --- | --- | --- |
| x64 | Clean | Startup off | Pending |
| x64 | 3.11.11, startup off | Startup off | Pending |
| x64 | 3.11.11, startup on | One tray instance | Pending |
| ARM64 | Clean | Startup off | Pending |
| ARM64 | 3.11.11, startup off | Startup off | Pending |
| ARM64 | 3.11.11, startup on | One tray instance | Pending |

1. On a fresh profile, run the clean check before installing anything. For
   upgrades, install 3.11.11, set startup as indicated and sign out and in.
   Wait for startup to finish before running the baseline check. Use 0 for
   startup off and 1 for startup on. Save the output for each step.

   ```powershell
   ./tests/InstalledPackage.ps1 -Stage Clean
   # Upgrade runs only, shown with startup on
   ./tests/InstalledPackage.ps1 -Stage Baseline -ExpectedInstances 1
   ```

2. Install the signed candidate in place without uninstalling. Sign out and
   in, then run the candidate check before launching manually. Use the expected
   count from the table. Compare the package family with the baseline.

   ```powershell
   ./tests/InstalledPackage.ps1 -Stage Candidate -ExpectedInstances 0
   ```

3. Launch twice and verify there is one tray icon. Repeat the candidate
   check with `-ExpectedInstances 1`. Toggle startup and repeat the sign-in
   check with the new count. The script reads the installed metadata and
   processes in this session. Check the actual tray and Settings state by eye.
4. Select a local PNG in Explorer and on the desktop. Press Space, check
   the image is visible and the window moves responsively, then press Escape.
   Record missing activation (#247) or blank windows (#251) with the OS build,
   selection location and whether the preview process is still running.
5. Open a text file through the preview. Preview a disposable copy again,
   exit from the tray and verify that the process exits and the copy can be renamed.
