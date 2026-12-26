#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Capture')]
param(
    [ValidateNotNullOrEmpty()][string]$ExportCsv = (Join-Path $PSScriptRoot '../listing-template.csv'),
    [Parameter(ParameterSetName = 'Capture')][string]$Wallpaper,
    [Parameter(ParameterSetName = 'Capture')][string]$Video,
    [Parameter(ParameterSetName = 'Capture')][switch]$NoBuild,
    [Parameter(ParameterSetName = 'Reuse', Mandatory)][string]$Screenshots
)

$ErrorActionPreference = 'Stop'
$store = Split-Path $PSScriptRoot
$root = Split-Path $store
$languages = @(& "$PSScriptRoot/Get-Languages.ps1" -AllLanguages).Language
$scenes = @(Get-Content -LiteralPath "$store/screenshots/scenes.json" -Raw | ConvertFrom-Json)
foreach ($scene in $scenes) {
    if ($scene.id -cnotmatch '^[a-z0-9-]+$' -or $scene.file -notmatch '^[\w -]+\.png$') {
        throw 'Invalid screenshot ID or file name.'
    }
}
if (($scenes.id | Sort-Object -Unique).Count -ne $scenes.Count -or
    ($scenes.file | Sort-Object -Unique).Count -ne $scenes.Count) { throw 'Duplicate screenshot ID or file.' }

$includeVideo = [bool]$Video
if ($Screenshots) {
    $videoName = ($scenes | Where-Object id -eq video).file
    $includeVideo = Test-Path -LiteralPath "$Screenshots/$($languages[0])/$videoName" -PathType Leaf
}
$selected = @($scenes | Where-Object { $includeVideo -or $_.id -ne 'video' })
if ($selected.Count -notin 1..10) { throw 'Expected one to ten desktop screenshots.' }

# A final line break distinguishes an empty last cell from a missing column.
$csvText = Get-Content -LiteralPath $ExportCsv -Raw -Encoding utf8
$rows = @(ConvertFrom-Csv -InputObject ($csvText + "`r`n"))
if (!$rows.Count) { throw 'Empty Partner Center export.' }
$columns = $rows[0].PSObject.Properties.Name
if ($columns[0] -ne 'Field' -or $columns[1] -ne 'ID' -or $columns[2] -notlike 'Type*' -or
    $columns[3] -ne 'default' -or (Compare-Object $languages @($columns | Select-Object -Skip 4))) {
    throw "Expected a Partner Center export with these language columns: $($languages -join ', ')"
}
$fields = @{}
foreach ($row in $rows) {
    if (!$row.Field) { continue }
    if ($fields.ContainsKey($row.Field)) { throw "Duplicate field: $($row.Field)" }
    $fields[$row.Field] = $row
}
# Partner Center treats omitted trailer rows differently from other omitted fields.
$trailerFields = @('TrailerToPlayAtTopOfListing')
$trailerFields += 1..15 | ForEach-Object {
    "Trailer$_", "TrailerTitle$_", "TrailerThumbnail$_", "TrailerClosedCaption$_", "TrailerAudioDescription$_"
}
$hasTrailer = $false
foreach ($name in $trailerFields) {
    if (!$fields.ContainsKey($name) -or !$fields[$name].ID -or !$fields[$name].($columns[2])) {
        throw "Missing trailer field: $name. Use a full export."
    }
    foreach ($column in $columns[3..($columns.Count-1)]) {
        $value = $fields[$name].$column
        if ($null -eq $value) { throw "Incomplete trailer field: $name/$column. Use a full export." }
        if ($name -match '^Trailer\d+$' -and ![string]::IsNullOrWhiteSpace($value)) { $hasTrailer = $true }
    }
}
if (!$hasTrailer) {
    $trailerWarning = 'Empty trailer fields can delete existing Partner Center trailers. If you have trailers, rebuild with -ExportCsv and a current full export before importing.'
    Write-Warning $trailerWarning
}

$updates = @{}
function Set-ListingValue([string]$Field, $Value, [int]$Limit = [int]::MaxValue, [switch]$Clear) {
    if (!$fields.ContainsKey($Field) -or !$fields[$Field].ID -or !$fields[$Field].($columns[2])) {
        throw "Missing Partner Center field or metadata: $Field"
    }
    if ($Clear) {
        # An empty cell inherits a nonempty default. Clear both for unused slots.
        $fields[$Field].default = ''
        $Value = ''
    } elseif ($Value -isnot [string] -or [string]::IsNullOrWhiteSpace($Value) -or $Value.Length -gt $Limit) {
        throw "Invalid $Field for $locale. Expected 1 to $Limit characters."
    }
    $fields[$Field].$locale = $Value
    $updates[$Field] = $true
}

function Set-ListingList([string]$Prefix, $Values, [int]$Capacity, [int]$Limit) {
    if ($Values -isnot [array] -or $Values.Count -gt $Capacity) { throw "Invalid $Prefix list for $locale" }
    for ($i = 0; $i -lt $Capacity; $i++) {
        $field = "$Prefix$($i+1)"
        if ($i -lt $Values.Count) {
            Set-ListingValue $field $Values[$i] $Limit
        } else {
            Set-ListingValue $field -Clear
        }
    }
}

function Join-ListingParagraphs([string]$Name, $Paragraphs) {
    if ($Paragraphs -isnot [array] -or !$Paragraphs.Count -or
        @($Paragraphs | Where-Object { $_ -isnot [string] -or [string]::IsNullOrWhiteSpace($_) }).Count) {
        throw "Invalid $Name paragraphs for $locale"
    }
    return ($Paragraphs -join "`n`n") -replace '\r?\n', "`r`n"
}

# Check every translation before starting the guest. IDs keep captions with their
# images when the optional video is omitted or the gallery order changes.
$hero = Get-Item -LiteralPath "$store/artwork/super-hero.png"
& "$PSScriptRoot/Test-Images.ps1" -SuperHero $hero.FullName
foreach ($locale in $languages) {
    $copy = Get-Content -LiteralPath "$store/listings/$locale.json" -Raw | ConvertFrom-Json
    Set-ListingValue Description (Join-ListingParagraphs Description $copy.Description) 10000
    Set-ListingValue ShortDescription $copy.ShortDescription 1000
    Set-ListingValue ReleaseNotes (Join-ListingParagraphs WhatsNew $copy.WhatsNew) 1500
    Set-ListingValue PromoImage1920x1080 "WinQuickLook/$($hero.Name)"
    Set-ListingList Feature $copy.Features 20 200
    $terms = $copy.SearchTerms
    if (@($terms | Sort-Object -Unique).Count -ne $terms.Count -or
        (($terms -join ' ') -split '\s+').Count -gt 21) { throw "Invalid search terms for $locale" }
    Set-ListingList SearchTerm $terms 7 40
    for ($i = 0; $i -lt $selected.Count; $i++) {
        $id = $selected[$i].id
        Set-ListingValue "DesktopScreenshot$($i+1)" "WinQuickLook/$locale/$id.png"
        Set-ListingValue "DesktopScreenshotCaption$($i+1)" $copy.Captions.$id 200
    }
}

foreach ($row in $rows) {
    if ($row.Field -match '^DesktopScreenshot(Caption)?\d+$' -and !$updates.ContainsKey($row.Field) -and
        ($row.PSObject.Properties.Value | Select-Object -Skip 3 | Where-Object { $_ })) {
        Write-Warning "$($row.Field) already has content and is outside the generated slots. It will remain unchanged."
    }
}

if (!$Screenshots) {
    $Screenshots = & "$PSScriptRoot/Capture-Screenshots.ps1" -AllLanguages -NoBuild:$NoBuild -Wallpaper $Wallpaper -Video $Video
}
foreach ($locale in $languages) {
    $folder = Join-Path $Screenshots $locale
    $complete = Get-Content -LiteralPath "$folder/complete.txt" -Raw
    if ($complete.Trim() -notlike "Captured $($selected.Count) files at * $locale (Preview only)") {
        throw "Expected a complete preview-only capture for $locale."
    }
    & "$PSScriptRoot/Test-Images.ps1" -Folder $folder -Names $selected.file
}

# Import folder expects a single CSV and paths starting with the folder's own name.
$run = Join-Path $root "artifacts/StoreListing/$([guid]::NewGuid())"
$dest = Join-Path $run 'WinQuickLook'
$null = New-Item -ItemType Directory -Path $dest -Force
Copy-Item -LiteralPath $hero.FullName -Destination $dest
foreach ($locale in $languages) {
    $null = New-Item -ItemType Directory -Path "$dest/$locale" -Force
    foreach ($scene in $selected) {
        Copy-Item -LiteralPath "$Screenshots/$locale/$($scene.file)" -Destination "$dest/$locale/$($scene.id).png"
    }
}
$rows | Where-Object { $updates.ContainsKey($_.Field) -or $_.Field -like 'Trailer*' } |
    Export-Csv -LiteralPath "$dest/listing.csv" -NoTypeInformation -Encoding utf8BOM
[IO.Compression.ZipFile]::CreateFromDirectory($dest, "$run/WinQuickLook.zip", [IO.Compression.CompressionLevel]::Optimal, $true)
Write-Host "Partner Center import folder: $dest"
if (!$hasTrailer) { Write-Warning $trailerWarning }
$dest
