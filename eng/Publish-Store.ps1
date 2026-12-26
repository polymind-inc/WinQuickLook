#Requires -Version 7.5
using namespace System.IO.Compression
using namespace System.Text.Json.Nodes

param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[1-9][0-9]{0,4}\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$')]
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$product = '9NJMTKK6JC0Q'
$application = "https://manage.devcenter.microsoft.com/v1.0/my/applications/$product"
$fileName = "WinQuickLook_$Version.0_x64_arm64_bundle.msixupload"
$package = Join-Path (Split-Path $PSScriptRoot) "artifacts/Store/$Version/$fileName"

function Invoke-Request([string]$Step, [hashtable]$Request) {
    try {
        $response = Invoke-WebRequest @Request -MaximumRedirection 0 -Verbose:$false
        if ($response.Content) {
            return $response.Content | ConvertFrom-Json -AsHashtable -DateKind String
        }
    } catch {
        # Responses and request URLs can contain access tokens or signed blob URLs.
        $status = $_.Exception.Response.StatusCode
        throw "$Step failed ($status). Check the workflow configuration and Partner Center."
    }
}

function Get-StoreToken {
    $oidc = Invoke-Request 'GitHub OIDC' @{
        Uri = "$env:ACTIONS_ID_TOKEN_REQUEST_URL&audience=api%3A%2F%2FAzureADTokenExchange"
        Headers = @{ Authorization = "Bearer $env:ACTIONS_ID_TOKEN_REQUEST_TOKEN" }
    }
    if (!$oidc.value) { throw 'Missing GitHub OIDC token.' }
    Write-Host "::add-mask::$($oidc.value)"
    $token = Invoke-Request 'Entra token exchange' @{
        Uri = "https://login.microsoftonline.com/$env:STORE_TENANT_ID/oauth2/v2.0/token"
        Method = 'Post'
        Body = @{
            client_id = $env:STORE_CLIENT_ID
            grant_type = 'client_credentials'
            client_assertion_type = 'urn:ietf:params:oauth:client-assertion-type:jwt-bearer'
            client_assertion = $oidc.value
            scope = 'https://manage.devcenter.microsoft.com/.default'
        }
    }
    if (!$token.access_token) { throw 'Missing Store access token.' }
    Write-Host "::add-mask::$($token.access_token)"
    return $token.access_token
}

function Invoke-Store([string]$Method, [string]$Path, $Submission) {
    $request = @{
        Method = $Method
        Uri = "$application$Path"
        Headers = @{ Authorization = "Bearer $accessToken" }
        ContentType = 'application/json; charset=utf-8'
    }
    if ($Submission) { $request.Body = ConvertTo-Json $Submission -Depth 100 -Compress }
    Invoke-Request "Store $Method $Path" $request
}

function Assert-Price($Submission) {
    $pricing = [JsonNode]::Parse((ConvertTo-Json $Submission.pricing -Depth 100))
    if (![JsonNode]::DeepEquals($publishedPricing, $pricing)) {
        throw 'The draft pricing differs from the published pricing. Check Partner Center.'
    }
}

function Assert-PublishedPackages($Submission) {
    # The Store can reorder packages. Each previous file and version must still be present.
    $retained = @($Submission.applicationPackages | Where-Object fileStatus -ne 'PendingUpload')
    if (($retained | Where-Object fileStatus -ne 'Uploaded') -or
        (Compare-Object $published.applicationPackages $retained -Property fileName, version -CaseSensitive)) {
        throw 'The draft does not preserve the published packages. Check Partner Center.'
    }
}

if ($env:GITHUB_REPOSITORY -cne 'polymind-inc/WinQuickLook' -or
    $env:GITHUB_EVENT_NAME -cne 'push' -or $env:GITHUB_REF -cne "refs/tags/v$Version") {
    throw 'A stable WinQuickLook tag push is required.'
}
if (!($env:STORE_TENANT_ID -as [guid]) -or !($env:STORE_CLIENT_ID -as [guid]) -or
    !$env:ACTIONS_ID_TOKEN_REQUEST_URL -or !$env:ACTIONS_ID_TOKEN_REQUEST_TOKEN) {
    throw 'Configure STORE_TENANT_ID, STORE_CLIENT_ID and GitHub OIDC for microsoft-store.'
}
& "$PSScriptRoot/Test-Store.ps1" -Path $package -Version "$Version.0"

$accessToken = Get-StoreToken
$app = Invoke-Store Get ''
if ($app.pendingApplicationSubmission) { throw 'A Store submission is already pending. Check Partner Center.' }
$previous = $app.lastPublishedApplicationSubmission.id
if ($app.id -ne $product -or $previous -notmatch '^[0-9]+$') { throw 'Expected the published WinQuickLook app.' }
$published = Invoke-Store Get "/submissions/$previous"
if ($published.pricing.priceId -notmatch '^Tier[1-9][0-9]*$') {
    throw 'Cannot confirm a paid Store price tier. Check Partner Center.'
}
$publishedPricing = [JsonNode]::Parse((ConvertTo-Json $published.pricing -Depth 100))
if (!$published.applicationPackages) { throw 'No published package versions to compare.' }
foreach ($existing in $published.applicationPackages) {
    if ([string]::IsNullOrWhiteSpace($existing.fileName)) { throw 'Cannot verify a published package name.' }
    if (!($existing.version -as [version])) { throw 'Cannot verify a published package version.' }
    if ([version]$existing.version -ge [version]"$Version.0") {
        throw 'The release must be newer than all published packages.'
    }
}

# Clone the published listing. Keep older packages for devices below the new minimum OS.
$draft = Invoke-Store Post '/submissions'
if ($draft.id -notmatch '^[0-9]+$' -or $draft.status -ne 'PendingCommit') { throw 'Expected a new Store draft.' }
$path = "/submissions/$($draft.id)"
Write-Host "Created Store submission $($draft.id)."
Assert-Price $draft
Assert-PublishedPackages $draft
$upload = [uri]$draft.fileUploadUrl
if ($upload.Scheme -ne 'https' -or $upload.Host -notlike '*.blob.core.windows.net' -or !$upload.Query) {
    throw 'Unexpected Store upload URL.'
}
$draft.targetPublishMode = 'Immediate'
$draft.applicationPackages += @(@{
    fileName = $fileName
    fileStatus = 'PendingUpload'
    minimumDirectXVersion = 'None'
    minimumSystemRam = 'None'
})
$null = Invoke-Store Put $path $draft

# The API expects an outer ZIP. Send only the SAS to Blob Storage.
$archive = Join-Path ([IO.Path]::GetTempPath()) "$([guid]::NewGuid()).zip"
try {
    $zip = [ZipFile]::Open($archive, [ZipArchiveMode]::Create)
    try {
        $null = [ZipFileExtensions]::CreateEntryFromFile($zip, $package, $fileName, [CompressionLevel]::NoCompression)
    } finally {
        $zip.Dispose()
    }
    $null = Invoke-Request 'Store ZIP upload' @{
        Method = 'Put'
        Uri = $upload
        Headers = @{ 'x-ms-blob-type' = 'BlockBlob'; 'x-ms-version' = '2021-12-02' }
        InFile = $archive
        ContentType = 'application/octet-stream'
    }
} finally {
    [IO.File]::Delete($archive)
}

$saved = Invoke-Store Get $path
Assert-Price $saved
$pending = @($saved.applicationPackages | Where-Object fileStatus -eq 'PendingUpload')
if ($saved.status -ne 'PendingCommit' -or $saved.targetPublishMode -ne 'Immediate' -or
    $pending.Count -ne 1 -or $pending[0].fileName -cne $fileName) {
    throw 'Unexpected Store draft state. Check Partner Center before committing.'
}
Assert-PublishedPackages $saved
$null = Invoke-Store Post "$path/commit"
for ($attempt = 1; $attempt -le 60; $attempt++) {
    if ($attempt -gt 1) { Start-Sleep -Seconds 10 }
    try {
        $result = Invoke-Store Get "$path/status"
    } catch {
        Write-Warning "Store status check $attempt of 60 for submission $($draft.id) failed. $($_.Exception.Message)"
        continue
    }
    if ($result.status -in 'PreProcessing', 'Certification', 'Release', 'PendingPublication', 'Publishing', 'Published') {
        Write-Host "Store accepted submission $($draft.id) ($($result.status)). Track certification in Partner Center."
        return
    }
    if ($result.status -notin 'PendingCommit', 'CommitStarted') {
        throw "Store submission $($draft.id) returned '$($result.status)'. Check Partner Center."
    }
}
throw "Timed out waiting for Store submission $($draft.id). Check Partner Center before retrying."
