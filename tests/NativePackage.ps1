#Requires -Version 7.0
using namespace System.IO.Compression

$ErrorActionPreference = 'Stop'
foreach ($name in 'nested/CoreCLR.dll', 'clrjit.dll', 'Reactor.dll', 'nested/Microsoft.UI.Reactor.dll',
    'System.Runtime.dll', 'nested/renamed.EXE', 'Microsoft.ui.xaml.dll', 'nested/native.dll') {
    $archive = [ZipArchive]::new([IO.MemoryStream]::new(), [ZipArchiveMode]::Update)
    try {
        $entry = $archive.CreateEntry($name)
        $architecture = 'x64'
        $image = $null
        if ($name -in 'Microsoft.ui.xaml.dll', 'nested/native.dll') {
            # Use the running PowerShell host as a native PE for the opposite target.
            if ([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -eq 'X64') { $architecture = 'arm64' }
            $image = (Get-Process -Id $PID).Path
            $expected = "Wrong CPU architecture for $name"
        } elseif ($name -in 'System.Runtime.dll', 'nested/renamed.EXE') {
            $image = [ZipArchive].Assembly.Location
            $expected = "Unexpected managed image $name"
        } else {
            $expected = "Unexpected runtime component $name"
        }
        if ($image) {
            $stream = $entry.Open()
            try {
                $stream.Write([IO.File]::ReadAllBytes($image))
            } finally {
                $stream.Dispose()
            }
        }

        try {
            & "$PSScriptRoot/../eng/Test-NativePackage.ps1" -Package $archive -Architecture $architecture
        } catch {
            if (!$_.Exception.Message.StartsWith($expected)) { throw }
            continue
        }
        throw "Unexpectedly accepted $name"
    } finally {
        $archive.Dispose()
    }
}
