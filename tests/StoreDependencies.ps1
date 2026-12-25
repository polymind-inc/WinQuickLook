#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$verify = "$PSScriptRoot/../eng/Test-StoreDependencies.ps1"
[xml]$manifest = @'
<Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.26100.0" />
    <PackageDependency Name="Microsoft.WindowsAppRuntime.2" Publisher="CN=Microsoft" MinVersion="2.2.0.0" />
</Dependencies>
'@

$runtime = $manifest.Dependencies.PackageDependency
foreach ($version in '2.2.0.0', '2.10.0.0') {
    $runtime.MinVersion = $version
    & $verify -Dependencies $manifest.Dependencies -FileName 'test.msix'
}

foreach ($case in @(
    @{ Name = 'Microsoft.WindowsAppRuntime.1'; MinVersion = '2.2.0.0' }
    @{ Name = 'Microsoft.WindowsAppRuntime.2'; MinVersion = '2.0.0.0' }
    @{ Name = 'Microsoft.WindowsAppRuntime.2'; MinVersion = '2.1.9999.0' }
    @{ Name = 'Microsoft.WindowsAppRuntime.2'; MinVersion = 'invalid' }
)) {
    $runtime.Name = $case.Name
    $runtime.MinVersion = $case.MinVersion
    try {
        & $verify -Dependencies $manifest.Dependencies -FileName 'test.msix'
    } catch {
        if ($_.Exception.Message -notlike 'Expected Microsoft.WindowsAppRuntime.2 *') { throw }
        continue
    }
    throw "Unexpectedly accepted $($runtime.Name) $($runtime.MinVersion)"
}
