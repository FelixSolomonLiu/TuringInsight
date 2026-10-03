[CmdletBinding()]
param(
    [string]$ReleaseVersion = '1.3.3',
    [string]$Revision = 'r76'
)

$ErrorActionPreference = 'Stop'

Write-Warning 'MSI 发行已停止。此兼容入口现在只会构建便携包；请改用 scripts/build-portable.ps1。'
& (Join-Path $PSScriptRoot 'build-portable.ps1') -ReleaseVersion $ReleaseVersion -Revision $Revision
exit $LASTEXITCODE
