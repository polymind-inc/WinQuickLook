#Requires -Version 7.5
using namespace System.IO.Compression

$ErrorActionPreference = 'Stop'
$root = [IO.Directory]::CreateTempSubdirectory('WinQuickLook-')
$file = 'WinQuickLook_4.0.0.0_x64_arm64_bundle.msixupload'
$appUrl = 'https://manage.devcenter.microsoft.com/v1.0/my/applications/9NJMTKK6JC0Q'
$environment = @{
    GITHUB_REPOSITORY = 'polymind-inc/WinQuickLook'
    GITHUB_EVENT_NAME = 'push'
    GITHUB_REF = 'refs/tags/v4.0.0'
    ACTIONS_ID_TOKEN_REQUEST_URL = 'https://oidc.invalid/?test=1'
    ACTIONS_ID_TOKEN_REQUEST_TOKEN = 'test'
    STORE_CLIENT_ID = [guid]::NewGuid().ToString()
    STORE_TENANT_ID = [guid]::NewGuid().ToString()
}
$original = @{}

function Start-Sleep($Seconds) {
    if ($Seconds -ne 10) { throw 'Unexpected polling interval.' }
    $state.sleeps++
}

# Exercise the actual publisher with an isolated package and no network access.
function Invoke-WebRequest {
    [CmdletBinding()]
    param($Uri, $Headers, $Method = 'Get', $Body, $ContentType, $InFile, $MaximumRedirection)

    if ($case -eq 'preview') { throw 'Unexpected network request for preview.' }
    if ($Uri -like "$appUrl*" -and $Headers.Authorization -ne 'Bearer store-token') { throw 'Missing access token.' }
    $result = switch ("$Method $Uri") {
        'Get https://oidc.invalid/?test=1&audience=api%3A%2F%2FAzureADTokenExchange' { @{ value = 'assertion' } }
        "Post https://login.microsoftonline.com/$env:STORE_TENANT_ID/oauth2/v2.0/token" {
            if ($Body.client_assertion -ne 'assertion' -or $Body.scope -ne 'https://manage.devcenter.microsoft.com/.default') {
                throw 'Wrong token exchange.'
            }
            @{ access_token = 'store-token' }
        }
        "Get $appUrl" {
            $app = @{ id = '9NJMTKK6JC0Q'; lastPublishedApplicationSubmission = @{ id = '10' } }
            if ($case -eq 'busy') { $app.pendingApplicationSubmission = @{ id = '11' } }
            $app
        }
        "Get $appUrl/submissions/10" {
            if ($case -eq 'free') { $draft.pricing.priceId = 'Free' }
            if ($case -eq 'base') { $draft.pricing.priceId = 'Base' }
            if ($case -eq 'unknown') { $draft.applicationPackages[0].version = $null }
            if ($case -eq 'old') { $draft.applicationPackages[0].version = '4.0.0.0' }
            $draft
        }
        "Post $appUrl/submissions" {
            $state.created = $true
            if ($case -eq 'changed') { $draft.pricing.priceId = 'Tier1013' }
            if ($case -eq 'incomplete') { $draft.applicationPackages = @() }
            $draft
        }
        "Put $appUrl/submissions/11" {
            $state.saved = $Body | ConvertFrom-Json -AsHashtable -DateKind String
            $state.saved
        }
        'Put https://test.blob.core.windows.net/upload?sig=test' {
            if ($Headers.Authorization -or $Headers.'x-ms-blob-type' -ne 'BlockBlob') { throw 'Wrong blob headers.' }
            $zip = [ZipFile]::OpenRead($InFile)
            try {
                if ($zip.Entries.Count -ne 1 -or $zip.Entries[0].FullName -cne $file) { throw 'Unexpected ZIP.' }
            } finally {
                $zip.Dispose()
            }
            $state.upload = $InFile
        }
        "Get $appUrl/submissions/11" {
            if ($case -eq 'market') { $state.saved.pricing.marketSpecificPricings.JP = 'Free' }
            if ($case -eq 'missing') { $state.saved.applicationPackages = @() }
            if ($case -eq 'dropped') { $state.saved.applicationPackages = @($state.saved.applicationPackages[-1]) }
            if ($case -eq 'replaced') { $state.saved.applicationPackages[0].fileName = 'other.msixupload' }
            if ($case -eq 'modified') { $state.saved.applicationPackages[0].version = '3.1.0.0' }
            if ($case -eq 'deleted') { $state.saved.applicationPackages[0].fileStatus = 'PendingDelete' }
            if ($case -eq 'reordered') { [array]::Reverse($state.saved.applicationPackages) }
            $state.saved
        }
        "Post $appUrl/submissions/11/commit" { $state.commits++ }
        "Get $appUrl/submissions/11/status" {
            $state.polls++
            if ($case -eq 'timeout' -or ($case -eq 'retry' -and $state.polls -eq 1)) {
                $errorResponse = [Exception]::new('Sensitive response body')
                $errorResponse | Add-Member -NotePropertyName Response -NotePropertyValue @{ StatusCode = 'ServiceUnavailable' }
                throw $errorResponse
            }
            $status = switch ($case) {
                rejected { 'CommitFailed' }
                awaiting { 'PendingPublication' }
                default { 'PreProcessing' }
            }
            @{ status = $status }
        }
        default { throw "Unexpected call to $Uri" }
    }
    @{ Content = $(if ($result) { ConvertTo-Json $result -Depth 20 }) }
}

try {
    foreach ($key in $environment.Keys) {
        $original[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $environment[$key])
    }
    $eng = New-Item -ItemType Directory -Path "$root/eng"
    Copy-Item -LiteralPath "$PSScriptRoot/../eng/Publish-Store.ps1" -Destination $eng
    Set-Content -LiteralPath "$eng/Test-Store.ps1" -Value 'param($Path, $Version)'
    $output = New-Item -ItemType Directory -Path "$root/artifacts/Store/4.0.0"
    Set-Content -LiteralPath "$output/$file" -Value 'test package'
    $cases = [ordered]@{
        preview = 'stable WinQuickLook tag'
        busy = 'already pending'
        free = 'paid Store price'
        base = 'paid Store price'
        unknown = 'Cannot verify'
        old = 'newer than'
        changed = 'pricing differs'
        market = 'pricing differs'
        missing = 'Unexpected Store draft'
        incomplete = 'preserve the published packages'
        dropped = 'preserve the published packages'
        replaced = 'preserve the published packages'
        modified = 'preserve the published packages'
        deleted = 'preserve the published packages'
        reordered = ''
        rejected = 'CommitFailed'
        retry = ''
        timeout = 'Timed out waiting for Store submission 11'
        awaiting = ''
        success = ''
    }
    foreach ($case in $cases.Keys) {
        $env:GITHUB_REF = if ($case -eq 'preview') { 'refs/tags/v4.0.0-rc2' } else { $environment.GITHUB_REF }
        $state = @{ commits = 0; polls = 0; sleeps = 0 }
        $draft = @{
            id = '11'
            status = 'PendingCommit'
            fileUploadUrl = 'https://test.blob.core.windows.net/upload?sig=test'
            pricing = @{ priceId = 'Tier1012'; marketSpecificPricings = @{ JP = 'Tier1014' } }
            listings = @{ 'ja-jp' = @{ title = 'テスト' } }
            applicationPackages = @(@{ fileName = 'previous.msixupload'; version = '3.0.0.0'; fileStatus = 'Uploaded' })
        }
        if ($case -eq 'reordered') {
            $draft.applicationPackages += @{ fileName = 'older.msixupload'; version = '2.0.0.0'; fileStatus = 'Uploaded' }
        }
        $failure = ''
        try { $warnings = & "$eng/Publish-Store.ps1" -Version 4.0.0 3>&1 6>$null } catch { $failure = $_.Exception.Message }
        if ($failure -notmatch $cases[$case] -or (!$cases[$case] -and $failure)) { throw "$case failed: $failure" }
        if ($case -eq 'retry' -and ("$warnings" -notmatch 'ServiceUnavailable' -or "$warnings" -match 'Sensitive response body')) {
            throw 'Expected the HTTP status without the response body in the retry warning.'
        }
        if ($case -in 'busy', 'free', 'base', 'unknown', 'old' -and $state.created) { throw "$case created a draft." }
        if ($case -eq 'incomplete' -and ($state.saved -or $state.upload)) { throw 'Saved an incomplete draft.' }
        $expectedPolls = switch ($case) {
            retry { 2 }
            timeout { 60 }
            rejected { 1 }
            awaiting { 1 }
            reordered { 1 }
            success { 1 }
            default { 0 }
        }
        if ($state.commits -ne [int]($expectedPolls -gt 0)) { throw "$case unexpected commit count." }
        if ($state.polls -ne $expectedPolls -or $state.sleeps -ne [Math]::Max(0, $expectedPolls - 1)) {
            throw "$case unexpected polling. Got $($state.polls) reads and $($state.sleeps) waits."
        }
        if ($state.upload -and (Test-Path -LiteralPath $state.upload)) { throw 'Temporary ZIP left behind.' }
    }
    $saved = $state.saved
    if (!$state.upload -or $saved.listings.'ja-jp'.title -ne 'テスト' -or $saved.targetPublishMode -ne 'Immediate' -or
        $saved.applicationPackages[0].fileStatus -ne 'Uploaded' -or $saved.applicationPackages[1].fileName -ne $file -or
        $saved.applicationPackages[1].fileStatus -ne 'PendingUpload' -or
        $saved.applicationPackages[1].minimumDirectXVersion -ne 'None' -or
        $saved.applicationPackages[1].minimumSystemRam -ne 'None') { throw 'Unexpected Store update.' }
    Write-Host 'Verified Store submission and paid pricing guards.'
} finally {
    foreach ($key in $original.Keys) { [Environment]::SetEnvironmentVariable($key, $original[$key]) }
    $root.Delete($true)
}
