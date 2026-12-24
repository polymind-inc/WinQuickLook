#Requires -Version 7.0
using namespace System.IO.Compression

param(
    [Parameter(Mandatory)][string]$Path,
    [Parameter(Mandatory)][version]$Version
)

$ErrorActionPreference = 'Stop'

function Read-PackageXml([ZipArchive]$Archive, [string]$Name) {
    $stream = $Archive.GetEntry($Name).Open()
    try {
        $document = [xml]::new()
        $document.Load($stream)
        return $document
    } finally {
        $stream.Dispose()
    }
}

function Assert-PackageIdentity($Identity) {
    # Match the existing Store listing, even if the project manifest changes.
    if ($Identity.Name -cne '63945shiba-yan.WinQuickLook' -or
        $Identity.Publisher -cne 'CN=E08B54D9-23EA-473D-8731-192043D7D2BB' -or
        $Identity.Version -ne $Version.ToString() -or $Version.Revision -ne 0) {
        throw 'Unexpected Store identity or package version.'
    }
}

function Assert-Machine([ZipArchive]$Package, [string]$Name, [string]$Architecture) {
    $stream = $Package.GetEntry($Name).Open()
    $image = [IO.MemoryStream]::new()
    try {
        $stream.CopyTo($image)
        $image.Position = 0
        $reader = [System.Reflection.PortableExecutable.PEReader]::new($image)
        try {
            $expected = if ($Architecture -eq 'arm64') { 'Arm64' } else { 'Amd64' }
            if ($reader.PEHeaders.CoffHeader.Machine.ToString() -ne $expected) {
                throw "Wrong CPU architecture for $Name in $Architecture package"
            }
        } finally {
            $reader.Dispose()
        }
    } finally {
        $image.Dispose()
        $stream.Dispose()
    }
}

$upload = [ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
try {
    $bundles = @($upload.Entries | Where-Object Name -Like '*.msixbundle')
    if ($bundles.Count -ne 1) { throw 'Expected exactly one bundle.' }
    $bundle = [ZipArchive]::new($bundles[0].Open())
    try {
        $index = Read-PackageXml $bundle 'AppxMetadata/AppxBundleManifest.xml'
        Assert-PackageIdentity $index.Bundle.Identity
        $locales = Get-ChildItem -Directory -LiteralPath "$PSScriptRoot/../src/WinQuickLook/Strings" -Name
        $resources = @($index.Bundle.Packages.Package | Where-Object Type -EQ 'resource')
        foreach ($resource in $resources) {
            if ($bundle.GetEntry($resource.FileName).Length -le 0) { throw "Missing $($resource.FileName)" }
        }
        $apps = @($index.Bundle.Packages.Package | Where-Object Type -EQ 'application')
        if (($apps.Architecture | Sort-Object) -join ',' -ne 'arm64,x64') {
            throw 'Expected an x64 and an ARM64 application.'
        }

        foreach ($app in $apps) {
            $package = [ZipArchive]::new($bundle.GetEntry($app.FileName).Open())
            try {
                $xml = Read-PackageXml $package 'AppxManifest.xml'
                Assert-PackageIdentity $xml.Package.Identity
                & "$PSScriptRoot/Test-StoreLanguages.ps1" -Application $xml.Package -Resources $resources -Locales $locales
                $application = $xml.Package.Applications.Application
                $startup = $application.Extensions.Extension | Where-Object Category -EQ 'windows.startupTask'
                if ($xml.Package.Identity.ProcessorArchitecture -ne $app.Architecture -or
                    $application.Id -cne 'App' -or $application.Executable -cne 'WinQuickLook.exe' -or
                    @($startup).Count -ne 1 -or $startup.Executable -cne $application.Executable -or
                    $startup.EntryPoint -cne 'Windows.FullTrustApplication' -or
                    $startup.StartupTask.TaskId -cne 'WinQuickLookTask' -or $startup.StartupTask.Enabled -ne 'false') {
                    throw "Invalid application registration in $($app.FileName)"
                }

                $dependencies = $xml.Package.Dependencies
                $runtime = $dependencies.PackageDependency | Where-Object Name -Like 'Microsoft.WindowsAppRuntime.*'
                if ($dependencies.TargetDeviceFamily.Name -ne 'Windows.Desktop' -or
                    $dependencies.TargetDeviceFamily.MinVersion -ne '10.0.26100.0' -or
                    @($runtime).Count -ne 1 -or !$runtime.Publisher -or !([version]$runtime.MinVersion)) {
                    throw "Unexpected Windows or Windows App Runtime dependency in $($app.FileName)"
                }
                Write-Host "$($app.Architecture) requires $($runtime.Name) >= $($runtime.MinVersion)"

                foreach ($name in 'WinQuickLook.exe', 'WinQuickLook.dll', 'Icon.ico', 'resources.pri',
                                  'Reactor.dll', 'Reactor.pri', 'coreclr.dll', 'System.Private.CoreLib.dll', 'hostfxr.dll', 'WebView2Loader.dll') {
                    if ($package.GetEntry($name).Length -le 0) { throw "Missing $name in $($app.FileName)" }
                }
                foreach ($native in 'WinQuickLook.exe', 'coreclr.dll', 'WebView2Loader.dll') {
                    Assert-Machine $package $native $app.Architecture
                }
                Write-Host "Verified $($app.FileName)"
            } finally {
                $package.Dispose()
            }
        }
    } finally {
        $bundle.Dispose()
    }
} finally {
    $upload.Dispose()
}
Get-FileHash -LiteralPath $Path -Algorithm SHA256
