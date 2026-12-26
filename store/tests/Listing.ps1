#Requires -Version 7.0
# Exercise CSV and image packaging without a real Partner Center export or desktop.
$ErrorActionPreference = 'Stop'
$store = Split-Path $PSScriptRoot
$root = Split-Path $store
$build = Join-Path $store 'scripts/Build-Listing.ps1'
$locales = @(& "$store/scripts/Get-Languages.ps1" -AllLanguages).Language
$temp = Join-Path $root "artifacts/StoreListingTests/$([guid]::NewGuid())"
$csv = Join-Path $temp 'export.csv'
$scenes = Get-Content -LiteralPath "$store/screenshots/scenes.json" -Raw | ConvertFrom-Json
$template = Import-Csv -LiteralPath "$store/listing-template.csv"
foreach ($row in $template) {
    if ($row.PSObject.Properties.Value | Select-Object -Skip 3 | Where-Object { $_ }) {
        throw "Unexpected listing content in the template: $($row.Field)"
    }
}
$fields = @('Title', 'Description', 'ShortDescription', 'ReleaseNotes', 'PromoImage1920x1080', 'TrailerToPlayAtTopOfListing')
$fields += 1..20 | ForEach-Object { "Feature$_" }
$fields += 1..7 | ForEach-Object { "SearchTerm$_" }
$fields += 1..5 | ForEach-Object { "DesktopScreenshot$_", "DesktopScreenshotCaption$_" }
$fields += 1..15 | ForEach-Object { "Trailer$_", "TrailerTitle$_", "TrailerThumbnail$_", "TrailerClosedCaption$_", "TrailerAudioDescription$_" }
$id = 0
$rows = foreach ($field in $fields) {
    $row = [ordered]@{ Field = $field; ID = ++$id; 'Type (種類)' = 'テキスト'; default = '' }
    foreach ($locale in $locales) { $row[$locale.ToLowerInvariant()] = '' }
    [pscustomobject]$row
}
($rows | Where-Object Field -eq Trailer1).default = 'https://example.invalid/trailer'
($rows | Where-Object Field -eq PromoImage1920x1080).'ja-jp' = 'https://example.invalid/old-hero'
($rows | Where-Object Field -eq TrailerThumbnail1).default = 'https://example.invalid/thumbnail'
($rows | Where-Object Field -eq TrailerTitle1).'ja-jp' = '引用符 " と, カンマ'
foreach ($row in $rows | Where-Object Field -Match '^(Feature|SearchTerm)\d+$') {
    $row.default = 'stale default'
    $row.'ja-jp' = 'stale translation'
}
($rows | Where-Object Field -eq Description).default = 'default value'
($rows | Where-Object Field -eq ReleaseNotes).'ja-jp' = 'Previous Store highlights'
$paths = @($temp)
try {
    $null = New-Item -ItemType Directory -Path $temp -Force
    $rows | Export-Csv -LiteralPath $csv -NoTypeInformation
    $bitmap = [Drawing.Bitmap]::new(1376, 774)
    try { $bitmap.Save("$temp/test.png", [Drawing.Imaging.ImageFormat]::Png) } finally { $bitmap.Dispose() }
    try {
        & "$store/scripts/Test-Images.ps1" -SuperHero "$temp/test.png"
        throw 'Accepted a screenshot-sized promotional image.'
    } catch {
        if ($_.Exception.Message -notlike 'Super Hero Art must be*') { throw }
    }
    $heroHash = (Get-FileHash -LiteralPath "$store/artwork/super-hero.png").Hash
    foreach ($case in 'template', 'export', 'video') {
        $count = if ($case -eq 'video') { 5 } else { 4 }
        $gallery = @($scenes | Where-Object { $count -eq 5 -or $_.id -ne 'video' })
        foreach ($locale in $locales) {
            $null = New-Item -ItemType Directory -Path "$temp/$locale" -Force
            foreach ($scene in $gallery) {
                Copy-Item -LiteralPath "$temp/test.png" -Destination "$temp/$locale/$($scene.file)"
            }
            "Captured $count files at 1376x774 $locale (Preview only)" | Set-Content "$temp/$locale/complete.txt"
        }

        $options = @{}
        $source = $template
        if ($case -eq 'export') {
            $options.ExportCsv = $csv
            $source = $rows
        }
        $folder = & $build -Screenshots $temp @options -WarningVariable warnings -WarningAction SilentlyContinue
        $run = Split-Path $folder
        if ($run -in $paths -or (Split-Path $run) -ne (Join-Path $root 'artifacts/StoreListing') -or
            (Split-Path $run -Leaf) -notmatch '^[a-f0-9-]{36}$') { throw "Unexpected output folder: $folder" }
        $paths += $run
        $expectedWarnings = if ($case -eq 'export') { 0 } else { 2 }
        if (@($warnings | Where-Object { $_ -like '*delete*trailers*' }).Count -ne $expectedWarnings) {
            throw "Expected $expectedWarnings trailer warnings for $case."
        }
        $listing = Import-Csv -LiteralPath "$folder/listing.csv"
        if ($listing.Field -contains 'Title' -or
            (Compare-Object ($source | Where-Object Field -like 'Trailer*' | ConvertTo-Csv) ($listing | Where-Object Field -like 'Trailer*' | ConvertTo-Csv))) {
            throw 'Unmanaged fields or trailer values changed.'
        }
        $description = $listing | Where-Object Field -eq Description
        if ($description.ID -ne '2' -or $description.default -ne ($source | Where-Object Field -eq Description).default -or
            $description.'Type (種類)' -ne 'テキスト' -or $description.'ja-jp' -notmatch '\r?\n\r?\n') {
            throw 'Missing export metadata or paragraph breaks.'
        }
        $highlights = $listing | Where-Object Field -eq ReleaseNotes
        $hero = $listing | Where-Object Field -eq PromoImage1920x1080
        $heroId = if ($case -eq 'export') { ($rows | Where-Object Field -eq PromoImage1920x1080).ID } else { '606' }
        if (!$hero -or $hero.ID -ne $heroId -or (Get-FileHash -LiteralPath "$folder/super-hero.png").Hash -ne $heroHash) {
            throw 'Missing promotional image or incorrect Partner Center field ID.'
        }
        $slots = @{}
        foreach ($row in $listing | Where-Object Field -Match '^(Feature|SearchTerm)\d+$') {
            $slots[$row.Field] = $row
        }
        if ($slots.Count -ne 27) { throw 'Expected all 20 feature and 7 keyword slots.' }
        $zip = [IO.Compression.ZipFile]::OpenRead("$run/WinQuickLook.zip")
        try {
            $heroPath = 'WinQuickLook/super-hero.png'
            if (!$zip.GetEntry('WinQuickLook/listing.csv') -or !$zip.GetEntry($heroPath) -or
                $zip.Entries.Count -ne 2 + $count*$locales.Count) {
                throw 'Unexpected import archive contents.'
            }
            $stream = $zip.GetEntry($heroPath).Open()
            try {
                if ((Get-FileHash -InputStream $stream).Hash -ne $heroHash) { throw 'Wrong promotional image in ZIP.' }
            } finally { $stream.Dispose() }
            foreach ($locale in $locales) {
                if ($hero.$locale -cne $heroPath) { throw "Missing promotional image path for $locale" }
                $copy = Get-Content -LiteralPath "$store/listings/$locale.json" -Raw | ConvertFrom-Json
                $expected = ($copy.WhatsNew -join "`r`n`r`n") -replace '\r?\n', "`r`n"
                if (!$expected -or $highlights.$locale -cne $expected) {
                    throw "Store highlights for $locale must come from WhatsNew."
                }
                foreach ($prefix in 'Feature', 'SearchTerm') {
                    $values = $copy.("${prefix}s")
                    $limit = if ($prefix -eq 'Feature') { 20 } else { 7 }
                    for ($i = 0; $i -lt $limit; $i++) {
                        $slot = $slots["$prefix$($i+1)"]
                        $expected = if ($i -lt $values.Count) { $values[$i] } else { '' }
                        if (!$slot -or $slot.$locale -cne $expected -or (!$expected -and $slot.default)) {
                            throw "Wrong $prefix slot $($i+1) for $locale"
                        }
                    }
                }
                for ($i = 1; $i -le $count; $i++) {
                    $image = ($listing | Where-Object Field -eq "DesktopScreenshot$i").$locale
                    $caption = ($listing | Where-Object Field -eq "DesktopScreenshotCaption$i").$locale
                    $key = $gallery[$i-1].id
                    if ($image -cne "WinQuickLook/$locale/$key.png" -or !$zip.GetEntry($image) -or $caption -cne $copy.Captions.$key) {
                        throw "Wrong image or caption at slot $i for $locale"
                    }
                }
            }
        } finally { $zip.Dispose() }
    }

    # Preserve the header and dimensions. Both corruption cases passed the old GDI+ check.
    $sample = "$temp/ja-JP/$($scenes[0].file)"
    $valid = [IO.File]::ReadAllBytes("$temp/test.png")
    foreach ($damage in 'truncated', 'crc', 'missing end') {
        $bytes = $valid.Clone()
        switch ($damage) {
            'truncated' { [Array]::Resize([ref]$bytes, [int]($bytes.Length / 2)) }
            'crc' { $bytes[-13] = $bytes[-13] -bxor 1 }
            'missing end' { [Array]::Resize([ref]$bytes, $bytes.Length - 12) }
        }
        [IO.File]::WriteAllBytes($sample, $bytes)
        try {
            & $build -ExportCsv $csv -Screenshots $temp
            throw "Accepted an invalid PNG: $damage"
        } catch {
            if ($_.Exception.Message -notlike 'Incomplete or corrupt PNG:*') { throw }
        }
    }
    [IO.File]::WriteAllBytes($sample, $valid)

    'Captured 5 files at 1376x774 ja-JP (Explorer)' | Set-Content "$temp/ja-JP/complete.txt"
    try {
        & $build -ExportCsv $csv -Screenshots $temp
        throw 'Accepted a screenshot set that includes Explorer.'
    } catch {
        if ($_.Exception.Message -notlike 'Expected a complete preview-only capture for ja-JP*') { throw }
    }

    $rows | Select-Object * -ExcludeProperty 'es-mx' | Export-Csv -LiteralPath $csv -NoTypeInformation
    try {
        & $build -ExportCsv $csv -Screenshots $temp
        throw 'Accepted an export missing a regional language.'
    } catch {
        if ($_.Exception.Message -notlike 'Expected a Partner Center export*') { throw }
    }

    $rows | ConvertTo-Csv -NoTypeInformation | ForEach-Object {
        if ($_ -like '"Trailer15",*') { $_ -replace ',""$', '' } else { $_ }
    } | Set-Content -LiteralPath $csv
    try {
        & $build -ExportCsv $csv -Screenshots $temp
        throw 'Accepted a truncated trailer row.'
    } catch {
        if ($_.Exception.Message -notlike 'Incomplete trailer field: Trailer15/*') { throw }
    }

    $rows | Where-Object Field -ne TrailerTitle15 | Export-Csv -LiteralPath $csv -NoTypeInformation
    try {
        & $build -ExportCsv $csv -Screenshots $temp
        throw 'Accepted a partial trailer export.'
    } catch {
        if ($_.Exception.Message -notlike 'Missing trailer field:*') { throw }
    }
} finally {
    foreach ($path in $paths) {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
    }
}
