#Requires -Version 7.0
param(
    [Parameter(Mandatory)][System.Xml.XmlElement]$Application,
    [System.Xml.XmlElement[]]$Resources,
    [Parameter(Mandatory)][string[]]$Locales
)

# Each application can use its own resources and compatible split language packages.
$architecture = $Application.Identity.ProcessorArchitecture
$languages = @($Application.Resources.Resource.Language)
foreach ($resource in $Resources) {
    if (!$resource.Architecture -or $resource.Architecture -in 'neutral', $architecture) {
        $languages += $resource.Resources.Resource.Language
    }
}
foreach ($locale in $Locales) {
    if ($locale -notin $languages) { throw "Missing language for $architecture in the Store bundle: $locale" }
}
