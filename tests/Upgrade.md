# Packaged installation and upgrade checks

Use a signed candidate on Windows 11 24H2 or later. Record the exact OS build,
package versions and Windows App Runtime version for each run in issue #368.
Use separate test accounts or snapshots so a clean install has no prior app state.

| CPU | Starting state | After sign-in | Result |
| --- | --- | --- | --- |
| x64 | Clean | Startup off | Pending |
| x64 | 3.11.11, startup off | Startup off | Pending |
| x64 | 3.11.11, startup on | One tray instance | Pending |
| ARM64 | Clean | Startup off | Pending |
| ARM64 | 3.11.11, startup off | Startup off | Pending |
| ARM64 | 3.11.11, startup on | One tray instance | Pending |

1. For upgrades, launch 3.11.11, set startup as indicated, and confirm the
   behavior after sign-in. Update in place without uninstalling.
2. Capture the following output before and after installation. Compare the
   package family, verify the native architecture and check the runtime
   dependency against the minimum printed by `eng/Test-Store.ps1`.

   ```powershell
   [Environment]::OSVersion.Version
   $package = Get-AppxPackage -Name 63945shiba-yan.WinQuickLook
   $package | Select-Object PackageFamilyName, Version, Architecture, Status
   $package.Dependencies | Select-Object Name, Version, Architecture, Status
   (Get-AppxPackageManifest $package).Package.Applications.Application.Extensions.OuterXml
   ```

3. Confirm the task ID remains `WinQuickLookTask`. Sign out and in. Check the
   expected state, launch manually if needed, then launch again and verify
   there is one tray icon. Toggle startup and repeat the sign-in check.
4. Select a local PNG in Explorer and on the desktop. Press Space, check
   the image is visible and the window moves responsively, then press Escape.
   Record missing activation (#247) or blank windows (#251) with the OS build,
   selection location and whether the preview process is still running.
5. Open a text file through the preview. Preview a disposable copy again,
   exit from the tray and verify that the process exits and the copy can be renamed.
