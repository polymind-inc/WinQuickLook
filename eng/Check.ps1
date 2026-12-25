#Requires -Version 7.0
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$Explorer,
    [string]$OfficeSamples
)

$ErrorActionPreference = 'Stop'

if ($OfficeSamples) {
    if (!$Explorer) { throw 'Use -OfficeSamples with -Explorer on an idle desktop.' }
    $OfficeSamples = (Resolve-Path -LiteralPath $OfficeSamples).Path
    foreach ($name in 'sample.docx', 'sample.xlsx', 'sample.pptx') {
        if (!(Test-Path -LiteralPath (Join-Path $OfficeSamples $name) -PathType Leaf)) {
            throw "Missing $name in the Office samples folder."
        }
    }
}

if ($Explorer -and (Get-Process -Name WinQuickLook -ErrorAction SilentlyContinue)) {
    throw 'Exit WinQuickLook from the tray before running the Explorer smoke test.'
}

function Invoke-DotNet([string[]]$Arguments) {
    Write-Host "dotnet $Arguments"
    & dotnet @Arguments
    if ($LASTEXITCODE) { throw "dotnet $($Arguments[0]) failed (exit $LASTEXITCODE)." }
}

$previousPlatform = $env:Platform
$previousConfiguration = $env:Configuration
Push-Location (Split-Path $PSScriptRoot)
try {
    $solution = 'WinQuickLook.slnx'
    $env:Platform = 'x64'
    $env:Configuration = $Configuration
    Invoke-DotNet @('restore', $solution, '-p:Platform=x64', '--locked-mode')
    Invoke-DotNet @('build', $solution, '-c', $Configuration, '-p:Platform=x64', '--no-restore')
    Invoke-DotNet @('test', $solution, '-c', $Configuration, '-p:Platform=x64', '--no-build')
    Invoke-DotNet @('format', $solution, '--verify-no-changes', '--no-restore')

    & ./tests/PreviewVersion.ps1
    if ($PSVersionTable.PSVersion -ge [version]'7.5') {
        & ./tests/StoreSubmission.ps1
    } else {
        Write-Warning 'Store submission tests require PowerShell 7.5 or later.'
    }
    & ./tests/NativePackage.ps1
    & ./tests/StoreDependencies.ps1
    & ./tests/Localization.ps1
    & ./tests/WinUIResources.ps1 -Configuration $Configuration

    if ($Explorer) {
        $command = if ($Configuration -eq 'Release') { 'publish' } else { 'build' }
        $output = "artifacts/Explorer/$Configuration"
        Invoke-DotNet @($command, 'src/WinQuickLook', '-c', $Configuration, '-p:Platform=x64', '-o', $output,
            '-p:WindowsPackageType=None', '-p:WindowsAppSDKSelfContained=true', '-p:RestoreLockedMode=true')
        & ./tests/ExplorerPreview.ps1 -Executable (Resolve-Path "$output/WinQuickLook.exe").Path -OfficeSamples $OfficeSamples
    }
}
finally {
    $env:Platform = $previousPlatform
    $env:Configuration = $previousConfiguration
    Pop-Location
}
