#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$verify = "$PSScriptRoot/../eng/Test-StoreDependencies.ps1"
[xml]$manifest = @'
<Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.26100.0" />
    <PackageDependency Name="Microsoft.WindowsAppRuntime.2" MinVersion="2.2.0.0"
        Publisher="CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US" />
</Dependencies>
'@

$runtime = $manifest.Dependencies.PackageDependency
foreach ($version in '2.2.0.0', '2.10.0.0') {
    $runtime.MinVersion = $version
    & $verify -Dependencies $manifest.Dependencies -FileName 'test.msix'
}

$runtime.MinVersion = '2.2.0.0'
foreach ($case in @(
    @{ Attribute = 'Name'; Value = 'Microsoft.WindowsAppRuntime.1' }
    @{ Attribute = 'Publisher'; Value = 'CN=Other Publisher' }
    @{ Attribute = 'MinVersion'; Value = '2.0.0.0' }
    @{ Attribute = 'MinVersion'; Value = '2.1.9999.0' }
    @{ Attribute = 'MinVersion'; Value = 'invalid' }
)) {
    $dependencies = $manifest.Dependencies.CloneNode($true)
    $dependencies.PackageDependency.SetAttribute($case.Attribute, $case.Value)
    try {
        & $verify -Dependencies $dependencies -FileName 'test.msix'
    } catch {
        if ($_.Exception.Message -notlike 'Expected Microsoft.WindowsAppRuntime.2 *') { throw }
        continue
    }
    throw "Unexpectedly accepted $($case.Attribute)=$($case.Value)"
}
