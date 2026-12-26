#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Build')]
param(
    [Parameter(ParameterSetName = 'Build')]
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [Parameter(ParameterSetName = 'Build')]
    [switch]$Explorer,
    [Parameter(ParameterSetName = 'Build')]
    [string]$OfficeSamples,
    [Parameter(ParameterSetName = 'Build')]
    [switch]$Gif,
    [Parameter(ParameterSetName = 'Build')]
    [switch]$ShellPreview,
    [Parameter(ParameterSetName = 'Scripts')]
    [switch]$ScriptsOnly,
    [switch]$Icons
)

$ErrorActionPreference = 'Stop'

if (($Gif -or $ShellPreview -or $OfficeSamples) -and !$Explorer) {
    throw 'Use -Gif, -ShellPreview or -OfficeSamples with -Explorer on an idle desktop.'
}

if ($Explorer) {
    . "$PSScriptRoot/../tests/ExplorerHelpers.ps1"
    $OfficeSamples = Test-ExplorerPrerequisites -OfficeSamples $OfficeSamples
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
    # These checks need neither a solution build nor an interactive desktop.
    foreach ($test in 'PreviewVersion', 'StoreSubmission', 'NativePackage', 'StoreDependencies', 'Localization', 'StoreLogo', 'ExplorerHarness', 'PerformanceHarness') {
        if ($test -eq 'StoreSubmission' -and $PSVersionTable.PSVersion -lt [version]'7.5') {
            Write-Warning 'Store submission tests require PowerShell 7.5 or later.'
            continue
        }
        Write-Host "Running tests/$test.ps1"
        & "./tests/$test.ps1"
    }
    foreach ($test in 'Screenshots', 'Listing') {
        Write-Host "Running store/tests/$test.ps1"
        & "./store/tests/$test.ps1"
    }
    if ($Icons) {
        Write-Host 'Running tests/Icons.py'
        python ./tests/Icons.py
        if ($LASTEXITCODE) { throw 'Icon regeneration check failed.' }
    }
    if ($ScriptsOnly) { return }

    $solution = 'WinQuickLook.slnx'
    $env:Platform = 'x64'
    $env:Configuration = $Configuration
    Invoke-DotNet @('restore', $solution, '-p:Platform=x64', '--locked-mode')
    Invoke-DotNet @('build', $solution, '-c', $Configuration, '-p:Platform=x64', '--no-restore')
    Invoke-DotNet @('test', $solution, '-c', $Configuration, '-p:Platform=x64', '--no-build')
    Invoke-DotNet @('format', $solution, '--verify-no-changes', '--no-restore')

    Write-Host 'Running tests/WinUIResources.ps1'
    $executable = & ./tests/WinUIResources.ps1 -Configuration $Configuration

    if ($Explorer) {
        # Debug can run the unpackaged build whose PRI we just checked. Release must exercise Native AOT.
        if ($Configuration -eq 'Release') {
            $output = 'artifacts/Explorer/Release'
            Invoke-DotNet @('publish', 'src/WinQuickLook', '-c', $Configuration, '-p:Platform=x64', '-o', $output,
                '-p:WindowsPackageType=None', '-p:WindowsAppSDKSelfContained=true', '-p:RestoreLockedMode=true')
            $executable = "$output/WinQuickLook.exe"
        }
        & ./tests/ExplorerPreview.ps1 -Executable $executable -Gif:$Gif -ShellPreview:$ShellPreview -OfficeSamples $OfficeSamples
    }
}
finally {
    $env:Platform = $previousPlatform
    $env:Configuration = $previousConfiguration
    Pop-Location
}
