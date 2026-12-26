#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Configuration
)

$ErrorActionPreference = 'Stop'

# Run immediately after the regular solution build, without cleaning. The
# unpackaged app must merge WinUI into its own index even on incremental builds.
$project = "$PSScriptRoot/../src/WinQuickLook/WinQuickLook.csproj"
$result = dotnet msbuild $project -t:Build "-p:Configuration=$Configuration" -p:Platform=x64 `
    -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true '-getProperty:ProjectPriFullPath,MakePriExeFullPath,TargetDir'
if ($LASTEXITCODE) { throw 'Unpackaged WinUI build failed.' }
$paths = ($result | ConvertFrom-Json).Properties

$dump = Join-Path ([IO.Path]::GetTempPath()) "WinQuickLook-$([guid]::NewGuid()).xml"
try {
    & $paths.MakePriExeFullPath dump /if $paths.ProjectPriFullPath /of $dump /o | Out-Null
    if ($LASTEXITCODE) { throw "Could not inspect $($paths.ProjectPriFullPath)" }
    $index = [xml](Get-Content -Raw -LiteralPath $dump)
    if ('Microsoft.UI.Xaml' -notin $index.PriInfo.ResourceMap.ResourceMapSubtree.name) {
        throw "WinUI resources missing from $($paths.ProjectPriFullPath)"
    }

    $icons = $index.SelectNodes("//ResourceMapSubtree[@name='Assets']/NamedResource[@name='Square44x44Logo.png']/Candidate")
    foreach ($size in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
        foreach ($variant in '', ', AlternateForm-UNPLATED', ', AlternateForm-LIGHTUNPLATED') {
            $qualifiers = "TargetSize-$size$variant"
            if ($qualifiers -notin $icons.qualifiers) {
                throw "Missing Square44x44Logo candidate ($qualifiers) in $($paths.ProjectPriFullPath)"
            }
        }
    }
} finally {
    if (Test-Path -LiteralPath $dump) { Remove-Item -LiteralPath $dump }
}

# Reuse this build for managed Explorer checks, including after an SDK change.
(Resolve-Path -LiteralPath (Join-Path $paths.TargetDir 'WinQuickLook.exe')).Path
