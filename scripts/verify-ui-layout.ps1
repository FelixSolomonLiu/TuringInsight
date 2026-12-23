[CmdletBinding()]
param(
    [ValidatePattern('^r[0-9]+$')]
    [string]$Revision
)

$ErrorActionPreference = 'Stop'
if (-not $PSBoundParameters.ContainsKey('Revision')) {
    $Revision = (& (Join-Path $PSScriptRoot 'read-release-version.ps1')).Revision
}
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$bundledDotnet = Join-Path $repositoryRoot '.tooling\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $bundledDotnet -PathType Leaf) { $bundledDotnet } else { 'dotnet' }
$project = Join-Path $repositoryRoot 'tools\UiLayoutVerifier\UiLayoutVerifier.csproj'
$reviewDirectory = Join-Path $repositoryRoot "outputs\$Revision-ui-review"

& $dotnet run --project $project -c Release -- $repositoryRoot $reviewDirectory
if ($LASTEXITCODE -ne 0) {
    throw "UI layout rendering failed with exit code $LASTEXITCODE. Review: $reviewDirectory"
}

$reportPath = Join-Path $reviewDirectory 'report.json'
$report = Get-Content -Raw -LiteralPath $reportPath | ConvertFrom-Json
if (-not $report.passed -or @($report.results).Count -ne 10 -or @($report.failures).Count -ne 0) {
    throw "UI layout report is incomplete or contains failures: $reportPath"
}
foreach ($result in $report.results) {
    if (-not $result.detectsOffsetRing -or -not $result.resizeRoundTripPassed -or @($result.errors).Count -ne 0) {
        throw "UI layout negative control or case failed: $($result.name)"
    }
}

Write-Output "Actual-control UI layout gate passed: $reportPath"

$pagesReportPath = Join-Path $reviewDirectory 'pages-report.json'
$pagesReport = Get-Content -Raw -LiteralPath $pagesReportPath | ConvertFrom-Json
if (-not $pagesReport.passed -or @($pagesReport.results).Count -ne 100 -or @($pagesReport.failures).Count -ne 0) {
    throw "Full-page rendering report is incomplete or failed: $pagesReportPath"
}
foreach ($result in $pagesReport.results) {
    if (-not $result.detectsClipping -or -not $result.resizeRoundTripPassed -or @($result.errors).Count -ne 0) {
        throw "Full-page rendering case failed: $($result.name)"
    }
    if ($result.name -match '^(SensorsPage|HardwarePage|HistoryAlertsPage|SettingsEnvironment)-' -and $result.templateRows -eq 0) {
        throw "Data-template page was tested without populated rows: $($result.name)"
    }
}
$pageCaseCount = @($pagesReport.results).Count
Write-Output "Full-page UI gate passed: $pageCaseCount actual-control cases. $pagesReportPath"

$quickReportPath = Join-Path $reviewDirectory 'quick-overview-report.json'
$quickReport = Get-Content -Raw -LiteralPath $quickReportPath | ConvertFrom-Json
if (-not $quickReport.passed -or @($quickReport.results).Count -ne 4 -or @($quickReport.failures).Count -ne 0) {
    throw "Quick overview layout report is incomplete or failed: $quickReportPath"
}
Write-Output "Quick overview UI gate passed: A/B layouts in Chinese and English. $quickReportPath"

$fanReportPath = Join-Path $reviewDirectory 'fan-control-report.json'
$fanReport = Get-Content -Raw -LiteralPath $fanReportPath | ConvertFrom-Json
if (-not $fanReport.passed -or @($fanReport.results).Count -ne 4 -or @($fanReport.failures).Count -ne 0) {
    throw "Fan control layout report is incomplete or failed: $fanReportPath"
}
Write-Output "Fan control UI gate passed: 4 cases. $fanReportPath"
