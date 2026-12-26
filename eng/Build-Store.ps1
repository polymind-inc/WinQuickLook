#Requires -Version 7.0
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[1-9][0-9]{0,4}\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$')]
    [string]$Version
)

$ErrorActionPreference = 'Stop'
if (($Version.Split('.') | Where-Object { [int]$_ -gt 65535 })) {
    throw 'Each MSIX version component must fit in 16 bits.'
}

$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src/WinQuickLook'
$output = Join-Path $root "artifacts/Store/$Version"

$properties = @(
    & "$PSScriptRoot/New-PackageProperties.ps1" -OutputDirectory $output -PackageVersion "$Version.0" -ProductVersion $Version
    '-p:Platform=x64'
    '-p:UapAppxPackageBuildMode=StoreUpload'
    '-p:AppxBundle=Always'
    '-p:AppxBundlePlatforms=x64|arm64'
)

# The x64 rebuild can reuse the secondary platform's old PRI and silently omit new languages.
dotnet clean "$project/WinQuickLook.csproj" -c Release -p:Platform=arm64
if ($LASTEXITCODE) { throw 'ARM64 clean failed.' }

dotnet build "$project/WinQuickLook.csproj" -c Release --no-incremental @properties
if ($LASTEXITCODE) { throw 'Store build failed.' }

$upload = Join-Path $output "WinQuickLook_$($Version).0_x64_arm64_bundle.msixupload"
& "$PSScriptRoot/Test-Store.ps1" -Path $upload -Version "$Version.0"
