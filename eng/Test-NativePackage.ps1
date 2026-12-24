#Requires -Version 7.0
using namespace System.IO.Compression

param(
    [Parameter(Mandatory)][ZipArchive]$Package,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Architecture
)

$ErrorActionPreference = 'Stop'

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
            if ($Name -eq 'WinQuickLook.exe') {
                # The managed apphost also has a native PE header. Check for the
                # runtime export emitted by the .NET Native AOT compiler.
                $exports = $reader.PEHeaders.PEHeader.ExportTableDirectory
                if (!$exports.Size -or $reader.HasMetadata) { throw "Expected a Native AOT executable for $Architecture" }
                $data = $reader.GetSectionData($exports.RelativeVirtualAddress).GetContent(0, $exports.Size)
                if (![Text.Encoding]::ASCII.GetString([byte[]]$data).Contains("DotNetRuntimeContractDescriptor`0")) {
                    throw "Missing Native AOT runtime export in $Architecture executable"
                }
            }
        } finally {
            $reader.Dispose()
        }
    } finally {
        $image.Dispose()
        $stream.Dispose()
    }
}

foreach ($name in 'WinQuickLook.exe', 'Icon.ico', 'resources.pri', 'Reactor.pri', 'WebView2Loader.dll') {
    if ($Package.GetEntry($name).Length -le 0) { throw "Missing $name in $Architecture package" }
}
foreach ($name in 'WinQuickLook.dll', 'Reactor.dll', 'coreclr.dll', 'System.Private.CoreLib.dll', 'hostfxr.dll') {
    if ($Package.GetEntry($name)) { throw "Unexpected $name in $Architecture package" }
}
foreach ($native in 'WinQuickLook.exe', 'WebView2Loader.dll') {
    Assert-Machine $Package $native $Architecture
}
