#Requires -Version 7.0
# Read-only checks for the current user. Run after sign-in, before manually launching the app.
param(
    [Parameter(Mandatory)][ValidateSet('Clean', 'Baseline', 'Candidate')][string]$Stage,
    [ValidateSet(0, 1)][int]$ExpectedInstances = 0,
    [version]$CandidateVersion = '4.0.0.0'
)

$ErrorActionPreference = 'Stop'
$os = [Environment]::OSVersion.Version
$cpu = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
if ($os -lt [version]'10.0.26100.0' -or $cpu -notin 'X64', 'Arm64') {
    throw "Unsupported Windows build or architecture: $os $cpu"
}

$package = Get-AppxPackage -Name 63945shiba-yan.WinQuickLook
$session = (Get-Process -Id $PID).SessionId
$instances = @(Get-Process -Name WinQuickLook -ErrorAction SilentlyContinue | Where-Object SessionId -EQ $session)
if ($Stage -eq 'Clean') {
    if ($package -or $instances.Count -or $ExpectedInstances) { throw 'Expected no package or running app.' }
    [pscustomobject]@{ Stage = $Stage; Windows = $os; Architecture = $cpu; Instances = 0 }
    return
}

$version = if ($Stage -eq 'Baseline') { [version]'3.11.11.0' } else { $CandidateVersion }
if (@($package).Count -ne 1 -or $package.Status -ne 'Ok' -or $package.IsDevelopmentMode -or
    $package.Publisher -cne 'CN=E08B54D9-23EA-473D-8731-192043D7D2BB' -or
    [version]$package.Version -ne $version -or $package.Architecture -ne $cpu) {
    throw "Expected the installed $cpu package $version. Found $($package.PackageFullName) $($package.Status)"
}
$manifest = (Get-AppxPackageManifest -Package $package.PackageFullName).Package
$app = $manifest.Applications.Application
$startup = $app.Extensions.Extension | Where-Object Category -EQ 'windows.startupTask'
if ($app.Id -cne 'App' -or @($startup).Count -ne 1 -or $startup.StartupTask.TaskId -cne 'WinQuickLookTask') {
    throw 'The application or startup task identity changed.'
}
$exe = Join-Path $package.InstallLocation $app.Executable
if ($instances.Count -ne $ExpectedInstances -or ($instances | Where-Object { $_.Path -ne $exe })) {
    throw "Expected $ExpectedInstances instance(s) of the installed app. Found $($instances.Count) WinQuickLook process(es)."
}

$runtime = $null
if ($Stage -eq 'Candidate') {
    $required = $manifest.Dependencies.PackageDependency | Where-Object Name -Like 'Microsoft.WindowsAppRuntime.*'
    $runtime = $package.Dependencies | Where-Object {
        $_.Name -eq $required.Name -and $_.Publisher -eq $required.Publisher -and
        $_.Architecture -eq $cpu -and $_.Status -eq 'Ok' -and [version]$_.Version -ge [version]$required.MinVersion
    }
    if (@($required).Count -ne 1 -or !$runtime) { throw 'Missing or incompatible Windows App Runtime dependency.' }
}

[pscustomobject]@{
    Stage = $Stage
    Windows = $os
    Architecture = $cpu
    Family = $package.PackageFamilyName
    Package = $package.PackageFullName
    Signature = $package.SignatureKind
    Task = $startup.StartupTask.TaskId
    Runtime = $runtime.PackageFullName
    Instances = $instances.Count
}
