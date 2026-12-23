#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '../eng/Get-PreviewVersion.ps1'

foreach ($case in @(
    @{ Tag = 'v4.0.0-alpha'; Revision = 3; Expected = '4.0.0.3' }
    @{ Tag = 'v4.0.0-beta'; Revision = 4; Expected = '4.0.0.4' }
    @{ Tag = 'v4.0.0-rc.1'; Revision = 5; Expected = '4.0.0.5' }
    @{ Tag = 'v4.0.0-preview2'; Revision = 0; Expected = '4.0.0.2' }
    @{ Tag = 'v4.0.0-preview3'; Revision = 6; Expected = '4.0.0.6' }
    @{ Tag = 'v5.1.2-beta.2'; Revision = 65535; Expected = '5.1.2.65535' }
)) {
    $actual = & $script -Tag $case.Tag -Revision $case.Revision
    if ($actual.ToString() -ne $case.Expected) { throw "Unexpected version $actual for $($case.Tag)" }
}

foreach ($tag in 'v4.0.0', 'v4.0.0-', 'v4.0.0-beta..2', 'v4.0.0-beta/2', 'v65536.0.0-alpha', 'v4.0.0-preview65536') {
    try {
        & $script -Tag $tag | Out-Null
    } catch {
        continue
    }
    throw "Unexpectedly accepted $tag"
}
