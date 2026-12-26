#Requires -Version 7.0
# Check the Sandbox boundary without launching a VM or touching the desktop.
$ErrorActionPreference = 'Stop'
$screenshots = Join-Path $PSScriptRoot '../screenshots'
$scenes = Get-Content -LiteralPath "$screenshots/scenes.json" -Raw | ConvertFrom-Json
$expected = $scenes | Where-Object id -ne 'video' | ForEach-Object { $_.file }
$samples = Get-ChildItem -LiteralPath "$screenshots/samples" -File | ForEach-Object { $_.BaseName + '.png' }
if (Compare-Object $expected $samples -CaseSensitive) {
    throw 'Capture samples must match the non-video scenes in screenshots/scenes.json.'
}

$scripts = Join-Path $PSScriptRoot '../scripts'
$languages = Join-Path $scripts 'Get-Languages.ps1'
if (@(& $languages -Language $null).Count) { throw 'Default capture should keep the guest language.' }
$jobs = @(& $languages -AllLanguages)
if (($jobs.Language -join ' ') -cne 'de-DE en-US es-ES es-MX fr-FR id-ID it-IT ja-JP ko-KR nl-NL pl-PL pt-BR pt-PT ro-RO ru-RU tr-TR uk-UA vi-VN zh-CN zh-TW') {
    throw 'Expected all supported resource languages, including regional variants.'
}
$selected = @(& $languages -Language ja-jp,pt-PT,pt-BR)
if (($selected.Language -join ' ') -cne 'ja-JP pt-PT pt-BR' -or
    $selected[0].FullScreen -cne '全画面表示の切り替え' -or $selected[1].FullScreen -eq $selected[2].FullScreen) {
    throw 'Expected canonical language names and per-locale UI labels in the requested order.'
}
foreach ($invalid in 'xx-XX', '../en-US', 'ja-JP') {
    try {
        & $languages -Language ja-jp,$invalid | Out-Null
        throw "Accepted an invalid or duplicate language: $invalid"
    } catch {
        if ($_.Exception.Message -notmatch '^(Unsupported|Duplicate) language:') { throw }
    }
}

$run = 'C:\A & B\Screenshots'
[xml]$xml = & "$scripts/sandbox/Configuration.ps1" -Run $run -Theme dark
$config = $xml.Configuration
if ($config.Networking -ne 'Disable' -or $config.ClipboardRedirection -ne 'Disable' -or $config.AudioInput -ne 'Disable') {
    throw 'Unexpected sandbox redirection or network access.'
}
$folders = $config.MappedFolders.MappedFolder
if ($folders.Count -ne 2 -or $folders[0].HostFolder -ne "$run\Input" -or $folders[0].SandboxFolder -ne 'C:\Capture' -or
    $folders[0].ReadOnly -ne 'true' -or $folders[1].HostFolder -ne "$run\Output" -or
    $folders[1].SandboxFolder -ne 'C:\Output' -or $folders[1].ReadOnly -ne 'false') {
    throw 'Only the new output directory should be writable from the guest.'
}
if (!$config.LogonCommand.Command.EndsWith('-File C:\Capture\Capture.ps1 -Theme Dark')) {
    throw 'The logon command must run the staged script with the chosen theme.'
}
foreach ($theme in 'Light', 'Auto') {
    [xml]$command = & "$scripts/sandbox/Configuration.ps1" -Run $run -Theme $theme.ToUpperInvariant()
    if (!$command.Configuration.LogonCommand.Command.EndsWith("-Theme $theme")) {
        throw "Expected canonical theme name $theme."
    }
}
try {
    & "$scripts/sandbox/Capture.ps1"
    throw 'The guest script did not reject host execution.'
} catch {
    if ($_.Exception.Message -notlike 'Use store/scripts/Capture-Screenshots.ps1*') { throw }
}
