param([string[]]$Language, [switch]$AllLanguages)

$ErrorActionPreference = 'Stop'
$resources = Join-Path $PSScriptRoot '../../src/WinQuickLook/Strings'
$available = Get-ChildItem -LiteralPath $resources -Directory -Name | Sort-Object
if ($AllLanguages) { $Language = $available }
$seen = @{}
foreach ($tag in $Language) {
    $locale = $available -eq $tag | Select-Object -First 1
    if (!$locale -or $locale -notmatch '^[a-z]{2}-[A-Z]{2}$') { throw "Unsupported language: $tag" }
    if ($seen[$locale]) { throw "Duplicate language: $tag" }
    $seen[$locale] = $true
    $xml = [xml](Get-Content -LiteralPath "$resources/$locale/Resources.resw" -Raw)
    $fullScreen = ($xml.root.data | Where-Object name -eq 'FullScreen').value
    if (!$fullScreen) { throw "Missing FullScreen translation for $locale" }
    [pscustomobject]@{ Language = $locale; FullScreen = $fullScreen }
}
