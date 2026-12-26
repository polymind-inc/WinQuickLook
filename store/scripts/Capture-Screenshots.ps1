#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Current')]
param(
    [Parameter(ParameterSetName = 'All', Mandatory)][switch]$AllLanguages,
    [Parameter(ParameterSetName = 'Selected', Mandatory)][ValidateNotNullOrEmpty()][string[]]$Language,
    [string]$Wallpaper,
    [string]$Video,
    [ValidateSet('Auto', 'Light', 'Dark')][string]$Theme = 'Auto',
    [switch]$NoBuild,
    [switch]$PrepareOnly
)

$ErrorActionPreference = 'Stop'
$store = Split-Path $PSScriptRoot
$root = Split-Path $store
$base = Join-Path $root 'artifacts/StoreScreenshots'
$build = Join-Path $base 'build'
$id = [guid]::NewGuid().ToString()
$run = Join-Path $base $id
$inputPath = Join-Path $run 'Input'
$output = Join-Path $run 'Output'
$jobs = @(& "$PSScriptRoot/Get-Languages.ps1" -Language $Language -AllLanguages:$AllLanguages)

if (!$PrepareOnly) { $null = Get-Command wsb.exe -ErrorAction Stop }
if ($Wallpaper -and $Wallpaper -notmatch '\.(png|jpe?g)$') { throw 'Use a PNG or JPEG wallpaper.' }
if ($Video -and $Video -notmatch '\.mp4$') { throw 'Use an MP4 video.' }
foreach ($file in $Wallpaper, $Video) {
    if ($file -and !(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing file: $file" }
}

if (!$NoBuild) {
    dotnet publish "$root/src/WinQuickLook" -c Release -p:Platform=x64 -o $build `
        -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -p:RestoreLockedMode=true | Out-Host
    if ($LASTEXITCODE) { throw 'Could not publish the unpackaged x64 app.' }
}
if (!(Test-Path -LiteralPath "$build/WinQuickLook.exe" -PathType Leaf)) { throw 'Run without -NoBuild first.' }

# The clean guest may lack the Visual C++ runtime needed by the Windows App SDK.
$crt = Get-Item "${env:ProgramFiles}/Microsoft Visual Studio/*/*/VC/Redist/MSVC/*/x64/Microsoft.VC*.CRT" |
    Sort-Object { [version]$_.Parent.Parent.Name } -Descending | Select-Object -First 1
if (!$crt) { throw 'Install the Visual Studio C++ x64 redistributable files.' }

$null = New-Item -ItemType Directory -Path "$inputPath/App", $output -Force
Get-ChildItem -LiteralPath $build -Exclude '*.pdb', '*.WebView2' |
    Copy-Item -Destination "$inputPath/App" -Recurse
Copy-Item "$crt/*.dll" "$inputPath/App"
Copy-Item -LiteralPath "$PSScriptRoot/sandbox/Capture.ps1", "$root/tests/ExplorerHelpers.ps1" -Destination $inputPath
Copy-Item -LiteralPath "$store/screenshots/samples" -Destination "$inputPath/Samples" -Recurse
if ($Video) { Copy-Item -LiteralPath $Video -Destination "$inputPath/Samples/03 Crossing.mp4" }
if ($Wallpaper) { Copy-Item -LiteralPath $Wallpaper -Destination "$inputPath/Wallpaper.img" }
if ($jobs.Count) {
    ConvertTo-Json -InputObject $jobs | Set-Content -LiteralPath "$inputPath/Languages.json" -Encoding utf8BOM
}

$config = & "$PSScriptRoot/sandbox/Configuration.ps1" -Run $run -Theme $Theme
$config | Set-Content -LiteralPath "$run/Capture.wsb"
Write-Host "Capture folder: $run"
if ($PrepareOnly) { return $run }

wsb.exe start --id $id --config $config | Out-Host
if ($LASTEXITCODE) { throw 'Windows Sandbox failed to start. Check the Windows optional feature and wsb.exe.' }
try {
    # The desktop inherits a redirected stdout pipe from wsb connect and keeps
    # it open until shutdown. Wait for the CLI only, outside the output pipeline.
    $connect = Start-Process wsb.exe -ArgumentList 'connect', '--id', $id -WindowStyle Hidden -PassThru
    try {
        if (!$connect.WaitForExit(30000) -or $connect.ExitCode) { throw 'Could not connect to the sandbox desktop.' }
    } finally { $connect.Dispose() }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $folders = if ($jobs.Count) { foreach ($job in $jobs) { Join-Path $output $job.Language } } else { $output }
    foreach ($folder in $folders) {
        Write-Host "Waiting for $folder"
        $timer.Restart()
        while (!(Test-Path -LiteralPath "$folder/complete.txt")) {
            if (Test-Path -LiteralPath "$output/error.txt") { throw (Get-Content -LiteralPath "$output/error.txt" -Raw) }
            if ($timer.Elapsed.TotalSeconds -gt 300) { throw "Capture timed out. Check $output/capture.log" }
            Start-Sleep -Milliseconds 500
        }
        $names = Get-ChildItem -LiteralPath "$inputPath/Samples" -File | ForEach-Object { $_.BaseName + '.png' }
        & "$PSScriptRoot/Test-Images.ps1" -Folder $folder -Names $names
        Get-Content -LiteralPath "$folder/complete.txt" | Write-Host
    }
}
finally {
    wsb.exe stop --id $id | Out-Host
    if ($LASTEXITCODE) { Write-Warning "Close the remaining sandbox with wsb stop --id $id" }
}

# Return just the validated output path for Build-Listing.ps1.
$output
