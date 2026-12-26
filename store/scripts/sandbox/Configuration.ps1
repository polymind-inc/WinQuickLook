param(
    [Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidateSet('Auto', 'Light', 'Dark')][string]$Theme
)

$inputPath = Join-Path $Run 'Input'
$output = Join-Path $Run 'Output'
# ValidateSet accepts any casing, but WinQuickLook reads exact registry values.
$Theme = switch ($Theme) {
    'Auto' { 'Auto' }
    'Light' { 'Light' }
    'Dark' { 'Dark' }
}
# Never expose the repository, user profile or an earlier capture to the guest.
@"
<Configuration>
  <Networking>Disable</Networking>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <AudioInput>Disable</AudioInput>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$([Security.SecurityElement]::Escape($inputPath))</HostFolder>
      <SandboxFolder>C:\Capture</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
    <MappedFolder>
      <HostFolder>$([Security.SecurityElement]::Escape($output))</HostFolder>
      <SandboxFolder>C:\Output</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File C:\Capture\Capture.ps1 -Theme $Theme</Command>
  </LogonCommand>
</Configuration>
"@
