#Requires -Version 7.0
# Build a committed revision with the same timing probes, without changing the working tree.
param([string]$Revision = 'HEAD', [switch]$FreshCodeViews)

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
$single = [IO.File]::Exists("$project/Preview/CodeView.cs")
if ($single) {
    # Include both staging and the visible update in presentation time.
    $service = [IO.File]::ReadAllText("$project/Preview/PreviewService.cs")
    $ready = 'if (next?.CodeView is { } view && next.TakePendingCode() is { } html)'
    if (!$service.Contains($ready)) { $ready = 'if (next?.UpdateContentAsync is { } update)' }
    if (!$service.Contains($ready)) { $ready = 'Session = next;' }
    Add-Measurement Preview/PreviewService.cs $ready 'PreviewTiming.Mark("Ready");'
    Add-Measurement Preview/PreviewService.cs 'if (previous is not null)' 'PreviewTiming.Publish();'
} else {
    Add-Measurement Preview/PreviewService.cs 'Session = next;' 'PreviewTiming.Mark("Ready"); PreviewTiming.Publish();'
}
Add-Measurement Preview/Handlers/TextPreviewHandler.cs 'await using var stream = new FileStream(path,' 'PreviewTiming.Mark("Read");'
Add-Measurement Preview/Handlers/TextPreviewHandler.cs 'ArrayPool<byte>.Shared.Return(buffer, clearArray: true);' '' 'PreviewTiming.Mark("Decoded");'
Add-Measurement Preview/Handlers/DocumentPreviewHandler.cs 'var document = Format(context.Extension, text);' 'PreviewTiming.Mark("Format");' 'PreviewTiming.Mark("Formatted");'
if ($single) {
    $disable = if ($FreshCodeViews) { 'current = null;' }
    $reuse = 'if (code && current is { CanReuse: true })'
    if (![IO.File]::ReadAllText("$project/Components/WebPreview.cs").Contains($reuse)) {
        $reuse = 'if (codeSlots is not null && current is { CanReuse: true })'
    }
    Add-Measurement Components/WebPreview.cs $reuse "$disable PreviewTiming.Mark(`"Initialize`");"
    Add-Measurement Components/WebPreview.cs 'return current.CreateSession(context, detail, glyph, size, html);' 'PreviewTiming.Mark("Reused"); PreviewTiming.Mark("Initialized"); html += PreviewTiming.Stripe();'
    Add-Measurement Components/WebPreview.cs 'var core = _view.CoreWebView2;' 'PreviewTiming.Mark("Navigate");'
    Add-Measurement Components/WebPreview.cs 'AutomationProperties.SetName(_view, name);' 'PreviewTiming.Mark("Navigated");'
} else {
    Add-Measurement Components/WebPreview.cs 'var view = new WebView2 { IsTabStop = false };' 'PreviewTiming.Mark("Initialize");'
}
Add-Measurement Components/WebPreview.cs 'core.NavigateToString(Header(assets, fontUri) + html);' 'html += PreviewTiming.Stripe(); PreviewTiming.Mark("Navigate");'
Add-Measurement Components/WebPreview.cs 'core.NavigationCompleted -= OnNavigationCompleted;' '' 'PreviewTiming.Mark("Navigated");'
Add-Measurement Components/WebPreview.cs 'var core = view.CoreWebView2;' '' 'PreviewTiming.Mark("Initialized");'

dotnet publish $project -c Release -p:Platform=x64 -p:WindowsPackageType=None -p:PublishAot=true `
    -p:WindowsAppSDKSelfContained=true -p:RestoreLockedMode=true -o "$build/app" | Out-Host
if ($LASTEXITCODE) { throw 'Native AOT publish failed.' }
$commit | Set-Content -LiteralPath "$build/commit.txt"
if ($FreshCodeViews) { New-Item -ItemType File -Path "$build/fresh-code-views" | Out-Null }
Write-Output $build
