#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Configuration
)

$ErrorActionPreference = 'Stop'

# Run immediately after the regular solution build, without cleaning. The
# unpackaged app must merge WinUI into its own index even on incremental builds.
$project = "$PSScriptRoot/../src/WinQuickLook/WinQuickLook.csproj"
$result = dotnet msbuild $project -t:Build "-p:Configuration=$Configuration" -p:Platform=x64 `
    -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true '-getProperty:ProjectPriFullPath,MakePriExeFullPath'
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
} finally {
    if (Test-Path -LiteralPath $dump) { Remove-Item -LiteralPath $dump }
}
