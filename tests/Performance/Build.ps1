#Requires -Version 7.0
# Build a committed revision with the same timing probes, without changing the working tree.
param([string]$Revision = 'HEAD')

$ErrorActionPreference = 'Stop'
$commit = git rev-parse --verify --end-of-options "$Revision^{commit}"
if ($LASTEXITCODE) { throw 'Expected a local commit or tag.' }
$build = Join-Path $PSScriptRoot "../../artifacts/Performance/$($commit.Substring(0, 12))-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
$build = (New-Item -ItemType Directory -Path $build).FullName
git archive --format=zip "--output=$build/source.zip" $commit -- src/WinQuickLook Directory.Build.props global.json nuget.config
if ($LASTEXITCODE) { throw 'Could not export the app sources.' }
[IO.Compression.ZipFile]::ExtractToDirectory("$build/source.zip", "$build/source")
$project = "$build/source/src/WinQuickLook"

# Fail closed if a revision changes a measurement boundary. Keep this overlay
# outside the shipping project so historical tags can use identical probes.
function Add-Measurement([string]$File, [string]$Anchor, [string]$Before, [string]$After) {
    $path = Join-Path $project $File
    $source = [IO.File]::ReadAllText($path)
    if ($source.Split([string[]]@($Anchor), [StringSplitOptions]::None).Length -ne 2) {
        throw "Expected one measurement point in $File for '$Anchor'."
    }
    [IO.File]::WriteAllText($path, $source.Replace($Anchor, "$Before $Anchor $After"))
}

Copy-Item -LiteralPath "$PSScriptRoot/PreviewTiming.cs" -Destination $project
Add-Measurement Preview/PreviewService.cs 'using var request = new CancellationTokenSource();' 'PreviewTiming.Begin(path);'
Add-Measurement Preview/PreviewService.cs 'Session = next;' 'PreviewTiming.Publish();'
Add-Measurement Preview/Handlers/TextPreviewHandler.cs 'await using var stream = new FileStream(path,' 'PreviewTiming.Mark("Read");'
Add-Measurement Preview/Handlers/TextPreviewHandler.cs 'ArrayPool<byte>.Shared.Return(buffer, clearArray: true);' '' 'PreviewTiming.Mark("Decoded");'
Add-Measurement Preview/Handlers/DocumentPreviewHandler.cs 'var document = Format(context.Extension, text);' 'PreviewTiming.Mark("Format");' 'PreviewTiming.Mark("Formatted");'
Add-Measurement Components/WebPreview.cs 'var view = new WebView2 { IsTabStop = false };' 'PreviewTiming.Mark("Initialize");'
Add-Measurement Components/WebPreview.cs 'var core = view.CoreWebView2;' '' 'PreviewTiming.Mark("Initialized");'
Add-Measurement Components/WebPreview.cs 'core.NavigateToString(Header(assets, fontUri) + html);' 'html += PreviewTiming.Stripe(); PreviewTiming.Mark("Navigate");'
Add-Measurement Components/WebPreview.cs 'core.NavigationCompleted -= OnNavigationCompleted;' '' 'PreviewTiming.Mark("Navigated");'

# Older revisions only navigate. Mark reuse only when the staged view is revealed.
if (Test-Path -LiteralPath "$project/Components/WebPreview.Code.cs") {
    # Only the benchmark can force fresh controls. Older opt-in revisions
    # also read the switch at window creation.
    Add-Measurement Components/WebPreviewHost.cs 'if (code && current is' 'if (!PreviewTiming.ReuseCode) current = null;'
    Add-Measurement Components/WebPreview.Code.cs 'if (IsInvalidated || core.CanGoBack || core.CanGoForward ||' 'html += PreviewTiming.Stripe(); PreviewTiming.Mark("Stage");'
    Add-Measurement Components/WebPreview.Code.cs 'view.Opacity = 0;' 'PreviewTiming.Mark("Masked");'
    Add-Measurement Components/WebPreview.Code.cs '_view!.Opacity = 1;' '' 'PreviewTiming.Mark("Reused");'
    Set-Content -LiteralPath "$build/reuse.txt" -Value 'WINQUICKLOOK_REUSE_CODE_VIEWS'
}

dotnet publish $project -c Release -p:Platform=x64 -p:WindowsPackageType=None -p:PublishAot=true `
    -p:WindowsAppSDKSelfContained=true -p:RestoreLockedMode=true -o "$build/app" | Out-Host
if ($LASTEXITCODE) { throw 'Native AOT publish failed.' }
$commit | Set-Content -LiteralPath "$build/commit.txt"
Write-Output $build
