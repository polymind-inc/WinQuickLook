#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

function Get-Placeholders([string]$Value) {
    [void][string]::Format($Value, 'sample')
    # Consume escaped braces before looking for a format item, including in "{{{0}}}".
    $items = foreach ($match in [regex]::Matches($Value, '\{\{|\}\}|(\{\d+[^{}]*\})')) {
        if ($match.Groups[1].Success) { $match.Value }
    }
    return ($items | Sort-Object) -join '|'
}

if ((Get-Placeholders 'Open in {{0}}') -ne '' -or
    (Get-Placeholders '{{{0}}}') -cne '{0}' -or
    (Get-Placeholders '{{0:N0}} {0:N0}') -cne '{0:N0}') {
    throw 'Escaped braces must remain literal when comparing format items'
}

function Read-Strings([string]$Locale) {
    $file = Join-Path $PSScriptRoot "../src/WinQuickLook/Strings/$Locale/Resources.resw"
    $xml = [xml](Get-Content -LiteralPath $file -Raw)
    $strings = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($entry in $xml.root.data) {
        if ([string]::IsNullOrWhiteSpace($entry.value)) { throw "$Locale has an empty $($entry.name)" }
        $strings.Add($entry.name, (Get-Placeholders $entry.value))
    }
    return $strings
}

$english = Read-Strings 'en-US'
$locales = Get-ChildItem -Directory -LiteralPath "$PSScriptRoot/../src/WinQuickLook/Strings" -Name
# All v3 locales are required. Also check any translations added since v3.
foreach ($required in 'de-DE', 'es-ES', 'es-MX', 'it-IT', 'ja-JP', 'pl-PL', 'pt-BR', 'pt-PT', 'ru-RU', 'zh-CN') {
    if ($required -notin $locales) { throw "Missing required locale $required" }
}
foreach ($locale in $locales) {
    if ($locale -eq 'en-US') { continue }
    $strings = Read-Strings $locale
    foreach ($key in $english.Keys) {
        if (!$strings.ContainsKey($key) -or $strings[$key] -cne $english[$key]) {
            throw "Missing key or incorrect placeholders in $locale for $key"
        }
    }
    if ($strings.Count -ne $english.Count) { throw "$locale contains unexpected keys" }
}

# A shared language is available to both apps. A platform-specific one is not.
$manifest = [xml]@'
<Package>
  <Identity ProcessorArchitecture="x64" />
  <Resources><Resource Language="en-US" /></Resources>
</Package>
'@
$split = [xml]@'
<Packages>
  <Package><Resources><Resource Language="ja-JP" /></Resources></Package>
  <Package Architecture="x64"><Resources><Resource Language="de-DE" /></Resources></Package>
</Packages>
'@
$check = "$PSScriptRoot/../eng/Test-StoreLanguages.ps1"
& $check -Application $manifest.Package -Resources $split.Packages.Package -Locales 'en-US', 'ja-JP', 'de-DE'
$manifest.Package.Identity.ProcessorArchitecture = 'arm64'
& $check -Application $manifest.Package -Resources $split.Packages.Package -Locales 'en-US', 'ja-JP'
try {
    & $check -Application $manifest.Package -Resources $split.Packages.Package -Locales 'de-DE'
    throw 'The ARM64 app incorrectly accepted an x64-only language'
} catch {
    if ($_.Exception.Message -notlike 'Missing language for arm64 *de-DE') { throw }
}
