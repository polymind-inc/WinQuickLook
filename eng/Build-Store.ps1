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
$manifest = Join-Path $output 'Package.appxmanifest'
New-Item -ItemType Directory -Force -Path $output | Out-Null

# Leave the source manifest unchanged, including after an interrupted build.
[xml]$xml = Get-Content -Raw -LiteralPath (Join-Path $project 'Package.appxmanifest')
$xml.Package.Identity.Version = "$Version.0"
$xml.Save($manifest)

$properties = @(
    '-p:Platform=x64'
    "-p:Version=$Version"
    "-p:StoreManifest=$manifest"
    '-p:RestoreLockedMode=true'
    '-p:SelfContained=true'
    '-p:GenerateAppxPackageOnBuild=true'
    '-p:UapAppxPackageBuildMode=StoreUpload'
    '-p:AppxBundle=Always'
    '-p:AppxBundlePlatforms=x64|arm64'
    '-p:AppxPackageSigningEnabled=false'
    "-p:AppxPackageDir=$output\"
)

# The x64 rebuild can reuse the secondary platform's old PRI and silently omit new languages.
dotnet clean "$project/WinQuickLook.csproj" -c Release -p:Platform=arm64
if ($LASTEXITCODE) { throw 'ARM64 clean failed.' }

dotnet build "$project/WinQuickLook.csproj" -c Release --no-incremental @properties
if ($LASTEXITCODE) { throw 'Store build failed.' }

$upload = Join-Path $output "WinQuickLook_$($Version).0_x64_arm64_bundle.msixupload"
& "$PSScriptRoot/Test-Store.ps1" -Path $upload -Version "$Version.0"
