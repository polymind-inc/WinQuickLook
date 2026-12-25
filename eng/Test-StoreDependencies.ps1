#Requires -Version 7.0
param(
    [Parameter(Mandatory)][System.Xml.XmlElement]$Dependencies,
    [Parameter(Mandatory)][string]$FileName
)

$ErrorActionPreference = 'Stop'
if ($Dependencies.TargetDeviceFamily.Name -ne 'Windows.Desktop' -or
    $Dependencies.TargetDeviceFamily.MinVersion -ne '10.0.26100.0') {
    throw "Unexpected Windows target in $FileName"
}

# Native AOT includes .NET, but WinUI still requires the Windows App Runtime.
$publisher = 'CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US'
$runtime = $Dependencies.PackageDependency | Where-Object Name -Like 'Microsoft.WindowsAppRuntime.*'
if (@($runtime).Count -ne 1 -or $runtime.Name -cne 'Microsoft.WindowsAppRuntime.2' -or
    $runtime.Publisher -cne $publisher -or ($runtime.MinVersion -as [version]) -lt [version]'2.2.0.0') {
    throw "Expected Microsoft.WindowsAppRuntime.2 >= 2.2.0.0 from '$publisher' in $FileName"
}
Write-Host "$FileName requires $($runtime.Name) >= $($runtime.MinVersion)"
