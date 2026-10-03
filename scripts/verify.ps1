[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [string]$OfflineSource = ''
)

$ErrorActionPreference = 'Stop'
$dashboardRepository = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dashboardLocalDotnet = Join-Path $dashboardRepository 'work\.dotnet\dotnet.exe'
$dashboardDotnet = if (Test-Path -LiteralPath $dashboardLocalDotnet) {
    $dashboardLocalDotnet
}
else {
    (Get-Command dotnet -ErrorAction Stop).Source
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

if (Test-Path -LiteralPath $dashboardLocalDotnet) {
    $dashboardWork = Join-Path $dashboardRepository 'work'
    $env:DOTNET_CLI_HOME = $dashboardWork
    $env:NUGET_PACKAGES = Join-Path $dashboardWork '.nuget\packages'
}

Push-Location $dashboardRepository
try {
    $dashboardRestoreArguments = @('restore', 'HardwareDashboard.sln')
    if ($OfflineSource) {
        $dashboardRestoreArguments += @('--source', (Resolve-Path $OfflineSource).Path)
    }
    else {
        $dashboardRestoreArguments += @('--configfile', 'NuGet.config')
    }

    & $dashboardDotnet @dashboardRestoreArguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed with exit code $LASTEXITCODE." }

    & $dashboardDotnet build 'HardwareDashboard.sln' -c $Configuration --no-restore
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE." }

    & $dashboardDotnet test 'HardwareDashboard.sln' -c $Configuration --no-build --no-restore
    if ($LASTEXITCODE -ne 0) { throw "dotnet test failed with exit code $LASTEXITCODE." }

    & $dashboardDotnet format 'HardwareDashboard.sln' --no-restore --verify-no-changes --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "dotnet format verification failed with exit code $LASTEXITCODE." }
}
finally {
    Pop-Location
}
