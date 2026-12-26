#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

# Store artwork should leave one eighth of the canvas clear on each edge.
foreach ($scale in 100, 125, 150, 200, 400) {
    $size = [int][Math]::Ceiling(50 * $scale / 100)
    $padding = [int][Math]::Round($size / 8)
    $logo = [System.Drawing.Bitmap]::new("$PSScriptRoot/../src/WinQuickLook/Assets/StoreLogo.scale-$scale.png")
    try {
        if ($logo.Width -ne $size -or $logo.Height -ne $size) { throw "Unexpected StoreLogo size at $scale%." }
        $margin = $size
        for ($y = 0; $y -lt $size; $y++) {
            for ($x = 0; $x -lt $size; $x++) {
                if ($logo.GetPixel($x, $y).A -eq 0) { continue }
                $edge = [Math]::Min([Math]::Min($x, $y), $size - 1 - [Math]::Max($x, $y))
                $margin = [Math]::Min($margin, $edge)
            }
        }
        if ($margin -ne $padding) { throw "StoreLogo at $scale% has $margin px of padding, expected $padding px." }
    } finally {
        $logo.Dispose()
    }
}
