#Requires -Version 7.0
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^v[1-9][0-9]*\.[0-9]+\.[0-9]+-preview[1-9][0-9]*$')]
    [string]$Tag
)

$ErrorActionPreference = 'Stop'
$version = [version]($Tag.Substring(1) -replace '-preview', '.')
if ($version.ToString(4).Split('.') | Where-Object { [int]$_ -gt 65535 }) {
    throw 'Each MSIX version component must fit in 16 bits.'
}

$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src/WinQuickLook'
$output = Join-Path $root "artifacts/Preview/$Tag"
New-Item -ItemType Directory -Force -Path $output | Out-Null
$manifest = Join-Path $output 'Package.appxmanifest'
[xml]$xml = Get-Content -Raw -LiteralPath "$project/Package.appxmanifest"
$xml.Package.Identity.Name = 'WinQuickLook.Preview'
$xml.Package.Identity.Publisher = 'CN=WinQuickLook Preview, OID.2.25.311729368913984317654407730594956997722=1'
$xml.Package.Identity.Version = $version.ToString()
$xml.Package.Properties.DisplayName = 'WinQuickLook Preview'
$xml.Package.Applications.Application.VisualElements.DisplayName = 'WinQuickLook Preview'
$xml.Save($manifest)

$properties = @(
    "-p:Version=$($Tag.Substring(1))"
    "-p:StoreManifest=$manifest"
    '-p:RestoreLockedMode=true'
    '-p:SelfContained=true'
    '-p:WindowsAppSDKSelfContained=true'
    '-p:GenerateAppxPackageOnBuild=true'
    '-p:UapAppxPackageBuildMode=SideloadOnly'
    '-p:AppxBundle=Never'
    '-p:AppxSymbolPackageEnabled=false'
    '-p:AppxPackageSigningEnabled=false'
    "-p:AppxPackageDir=$output\"
)

foreach ($architecture in 'x64', 'arm64') {
    dotnet build "$project/WinQuickLook.csproj" -c Release --no-incremental "-p:Platform=$architecture" @properties
    if ($LASTEXITCODE) { throw "Preview build failed for $architecture." }

    $name = "WinQuickLook_${version}_$architecture"
    $path = Join-Path $output "${name}_Test/$name.msix"
    $package = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        $reader = [IO.StreamReader]::new($package.GetEntry('AppxManifest.xml').Open())
        try {
            [xml]$app = $reader.ReadToEnd()
        } finally {
            $reader.Dispose()
        }

        $identity = $app.Package.Identity
        if ($identity.Name -cne 'WinQuickLook.Preview' -or
            $identity.Publisher -cnotlike '*, OID.2.25.311729368913984317654407730594956997722=1' -or
            $identity.ProcessorArchitecture -ne $architecture -or
            $identity.Version -ne $version.ToString() -or $package.GetEntry('AppxSignature.p7x')) {
            throw "Invalid unsigned preview package: $name"
        }
        if ($app.Package.Dependencies.PackageDependency) { throw "Unexpected package dependency in $name" }
        foreach ($file in 'WinQuickLook.exe', 'coreclr.dll', 'Microsoft.ui.xaml.dll', 'WebView2Loader.dll') {
            if ($package.GetEntry($file).Length -le 0) { throw "Missing $file in $name" }
        }
    } finally {
        $package.Dispose()
    }

    $asset = Join-Path $output "WinQuickLook-$Tag-$architecture.msix"
    Copy-Item -LiteralPath $path -Destination $asset -Force
    Get-FileHash -LiteralPath $asset -Algorithm SHA256
}
