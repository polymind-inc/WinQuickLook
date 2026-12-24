#Requires -Version 7.0
using namespace System.IO.Compression

$ErrorActionPreference = 'Stop'
foreach ($name in 'nested/CoreCLR.dll', 'clrjit.dll', 'Reactor.dll', 'nested/Microsoft.UI.Reactor.dll',
    'System.Runtime.dll', 'nested/renamed.EXE') {
    $archive = [ZipArchive]::new([IO.MemoryStream]::new(), [ZipArchiveMode]::Update)
    try {
        $entry = $archive.CreateEntry($name)
        if ($name -in 'System.Runtime.dll', 'nested/renamed.EXE') {
            $stream = $entry.Open()
            try {
                $stream.Write([IO.File]::ReadAllBytes([ZipArchive].Assembly.Location))
            } finally {
                $stream.Dispose()
            }
            $expected = "Unexpected managed image $name"
        } else {
            $expected = "Unexpected runtime component $name"
        }

        try {
            & "$PSScriptRoot/../eng/Test-NativePackage.ps1" -Package $archive -Architecture x64
        } catch {
            if (!$_.Exception.Message.StartsWith($expected)) { throw }
            continue
        }
        throw "Unexpectedly accepted $name"
    } finally {
        $archive.Dispose()
    }
}
