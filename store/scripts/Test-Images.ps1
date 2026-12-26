param(
    [Parameter(ParameterSetName = 'Screenshots', Mandatory)][string]$Folder,
    [Parameter(ParameterSetName = 'Screenshots', Mandatory)][string[]]$Names,
    [Parameter(ParameterSetName = 'Artwork', Mandatory)][string]$SuperHero
)

$ErrorActionPreference = 'Stop'
if ($SuperHero) {
    $images = @(Get-Item -LiteralPath $SuperHero)
} else {
    $images = @(Get-ChildItem -LiteralPath $Folder -Filter '*.png' -File)
    if (Compare-Object $Names @($images.Name)) { throw "Unexpected screenshot set in $Folder" }
}
if (!('StorePngIntegrity' -as [type])) { Add-Type -Path "$PSScriptRoot/PngIntegrity.cs" }
foreach ($image in $images) {
    if ($image.Length -gt 50MB) { throw "Invalid image: $image exceeds 50 MB." }
    $bytes = [IO.File]::ReadAllBytes($image.FullName)
    if (![StorePngIntegrity]::IsComplete($bytes)) { throw "Incomplete or corrupt PNG: $image" }
    $stream = [IO.MemoryStream]::new($bytes, $false)
    try {
        $bitmap = [Drawing.Image]::FromStream($stream, $false, $true)
        try {
            if ($bitmap.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or
                $bitmap.Width -lt 1366 -or $bitmap.Height -lt 768 -or
                $bitmap.Width * 9 -ne $bitmap.Height * 16) { throw "Invalid image: $image" }
            if ($SuperHero -and $bitmap.Width -notin 1920, 3840) {
                throw "Super Hero Art must be 1920x1080 or 3840x2160: $image"
            }
        } finally { $bitmap.Dispose() }
    } finally { $stream.Dispose() }
}
