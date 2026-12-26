#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][version]$PackageVersion,
    [Parameter(Mandatory)][string]$ProductVersion,
    [switch]$Preview
)

$ErrorActionPreference = 'Stop'
# Always generate a separate copy so an interrupted build leaves the source manifest intact.
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$manifest = Join-Path $OutputDirectory 'Package.appxmanifest'
[xml]$xml = Get-Content -Raw -LiteralPath "$PSScriptRoot/../src/WinQuickLook/Package.appxmanifest"
$xml.Package.Identity.Version = $PackageVersion.ToString(4)
if ($Preview) {
    $xml.Package.Identity.Name = 'WinQuickLook.Preview'
    $xml.Package.Identity.Publisher = 'CN=WinQuickLook Preview, OID.2.25.311729368913984317654407730594956997722=1'
    $xml.Package.Properties.DisplayName = 'WinQuickLook Preview'
    $xml.Package.Applications.Application.VisualElements.DisplayName = 'WinQuickLook Preview'
}
$xml.Save($manifest)

"-p:Version=$ProductVersion"
"-p:StoreManifest=$manifest"
'-p:RestoreLockedMode=true'
'-p:SelfContained=true'
'-p:GenerateAppxPackageOnBuild=true'
'-p:AppxPackageSigningEnabled=false'
"-p:AppxPackageDir=$OutputDirectory\"
