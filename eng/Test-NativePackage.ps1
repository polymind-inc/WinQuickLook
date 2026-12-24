#Requires -Version 7.0
using namespace System.IO.Compression

param(
    [Parameter(Mandatory)][ZipArchive]$Package,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Architecture
)

$ErrorActionPreference = 'Stop'

function Assert-NativeImage([ZipArchiveEntry]$Entry, [string]$Architecture) {
    $name = $Entry.FullName
    $file = [IO.Path]::GetFileName($name)
    if ($file -in 'WinQuickLook.dll', 'Reactor.dll', 'Microsoft.UI.Reactor.dll', 'System.Private.CoreLib.dll',
        'coreclr.dll', 'clrjit.dll', 'hostfxr.dll', 'hostpolicy.dll', 'mscordaccore.dll', 'mscordbi.dll', 'createdump.exe') {
        throw "Unexpected runtime component $name in $Architecture package"
    }
    $stream = $Entry.Open()
    $image = [IO.MemoryStream]::new()
    try {
        $stream.CopyTo($image)
        $image.Position = 0
        $reader = [System.Reflection.PortableExecutable.PEReader]::new($image)
        try {
            if ($reader.HasMetadata -or $reader.PEHeaders.CorHeader) {
                throw "Unexpected managed image $name in $Architecture package"
            }
            $expected = if ($Architecture -eq 'arm64') { 'Arm64' } else { 'Amd64' }
            if ($name -in 'WinQuickLook.exe', 'WebView2Loader.dll' -and $reader.PEHeaders.CoffHeader.Machine.ToString() -ne $expected) {
                throw "Wrong CPU architecture for $Name in $Architecture package"
            }
            if ($Name -eq 'WinQuickLook.exe') {
                # The managed apphost also has a native PE header. Check for the
                # runtime export emitted by the .NET Native AOT compiler.
                $exports = $reader.PEHeaders.PEHeader.ExportTableDirectory
                if (!$exports.Size) { throw "Expected a Native AOT executable for $Architecture" }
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

foreach ($entry in $Package.Entries) {
    if ($entry.FullName -match '\.(dll|exe)$') {
        Assert-NativeImage $entry $Architecture
    }
}
foreach ($name in 'WinQuickLook.exe', 'Icon.ico', 'resources.pri', 'Microsoft.UI.Reactor.pri', 'WebView2Loader.dll') {
    if ($Package.GetEntry($name).Length -le 0) { throw "Missing $name in $Architecture package" }
}
