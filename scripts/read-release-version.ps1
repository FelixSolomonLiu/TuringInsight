[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$propsPath = Join-Path $PSScriptRoot '..\Directory.Build.props'
[xml]$props = Get-Content -Raw -LiteralPath $propsPath
$version = $props.SelectSingleNode('/Project/PropertyGroup/TuringInsightVersion').InnerText
$revision = $props.SelectSingleNode('/Project/PropertyGroup/TuringInsightRevision').InnerText
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $revision -notmatch '^\d{1,5}$' -or [int]$revision -gt 65535) {
    throw "Invalid TuringInsight release version in $propsPath."
}

[pscustomobject]@{
    Version = $version
    Revision = "r$revision"
}
