#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

function Read-Strings([string]$Locale) {
    $file = Join-Path $PSScriptRoot "../src/WinQuickLook/Strings/$Locale/Resources.resw"
    $xml = [xml](Get-Content -LiteralPath $file -Raw)
    $strings = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($entry in $xml.root.data) {
        if ([string]::IsNullOrWhiteSpace($entry.value)) { throw "$Locale has an empty $($entry.name)" }
        [void][string]::Format($entry.value, 'sample')
        $strings.Add($entry.name, ([regex]::Matches($entry.value, '\{\d+[^}]*\}').Value | Sort-Object) -join '|')
    }
    return $strings
}

$english = Read-Strings 'en-US'
foreach ($locale in 'de-DE', 'es-ES', 'es-MX', 'it-IT', 'ja-JP', 'pl-PL', 'pt-BR', 'pt-PT', 'ru-RU', 'zh-CN') {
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
