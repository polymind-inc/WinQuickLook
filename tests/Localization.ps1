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
