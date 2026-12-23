#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Tag,
    [ValidateRange(0, 65535)][int]$Revision = 0
)

if ($Tag -cnotmatch '^v(?<base>[1-9][0-9]{0,4}(\.(0|[1-9][0-9]{0,4})){2})-(?<label>[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)$') {
    throw 'Invalid pre-release tag.'
}
$base = $Matches.base
# Preserve the original local previewN convention when no CI revision is supplied.
if (!$Revision -and $Matches.label -cmatch '^preview([1-9][0-9]*)$') {
    $Revision = [int]$Matches[1]
}
$version = [version]"$base.$Revision"
if ($version.ToString(4).Split('.') | Where-Object { [int]$_ -gt 65535 }) {
    throw 'Each MSIX version component must fit in 16 bits.'
}
$version
