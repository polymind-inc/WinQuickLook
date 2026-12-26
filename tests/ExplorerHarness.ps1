#Requires -Version 7.0
# Exercise the desktop harness without opening Explorer or sending keystrokes.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ExplorerHelpers.ps1"

$url = 'file:///C:/Test'
$window = @{ LocationURL = 'file:///C:/Other' }
try {
    Assert-ExplorerFocus
    throw 'Accepted a different Explorer folder.'
} catch [InvalidOperationException] {}

$app = [Diagnostics.Process]::GetCurrentProcess()
try {
    Wait-ExplorerCondition 'late result' { Start-Sleep -Milliseconds 30; $true } -TimeoutMs 10
    throw 'Accepted a result after the deadline.'
} catch [TimeoutException] {
} finally {
    $app.Dispose()
}

# A caller can already have a $folder variable and files with the same names.
$folder = New-Item -ItemType Directory -Path (Join-Path $env:TEMP "WinQuickLook-$([guid]::NewGuid())")
$context = @{ Folder = $folder; CreatedFiles = [Collections.Generic.List[string]]::new() }
try {
    foreach ($name in 'sample.rtf', 'Static.gif') {
        $path = Join-Path $folder.FullName $name
        [IO.File]::WriteAllText($path, 'original')
        try {
            $script = if ($name -eq 'sample.rtf') { 'ExplorerShell' } else { 'ExplorerGif' }
            try {
                & "$PSScriptRoot/$script.ps1"
                throw "$script ran without an explicit test context."
            } catch [InvalidOperationException] {}
            try {
                New-ExplorerSample $context $name ([byte[]](1, 2))
                throw "Overwrote $name."
            } catch [IO.IOException] {}
            if ($context.CreatedFiles.Count -or [IO.File]::ReadAllText($path) -cne 'original') {
                throw "An existing file was changed or scheduled for deletion."
            }
        } finally {
            [IO.File]::Delete($path)
        }
    }
} finally {
    $folder.Delete()
}
