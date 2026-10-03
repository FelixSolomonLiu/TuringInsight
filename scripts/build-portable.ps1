[CmdletBinding()]
param(
    [string]$ReleaseVersion = '1.3.3',
    [string]$Revision = 'r77',
    [string]$SigningCertificateThumbprint,
    [switch]$RequireSignature,
    [switch]$IncludeReviewEvidence
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($ReleaseVersion) -or [string]::IsNullOrWhiteSpace($Revision)) {
    throw 'ReleaseVersion and Revision are required.'
}

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$outputDirectory = Join-Path $repositoryRoot 'outputs'
$bundledDotnet = Join-Path $repositoryRoot '.tooling\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $bundledDotnet -PathType Leaf) { $bundledDotnet } else { 'dotnet' }
$artifactName = "TuringInsight-$ReleaseVersion-win-x64-portable-$Revision"
$payload = Join-Path $outputDirectory $artifactName
$portableZip = Join-Path $outputDirectory "$artifactName.zip"
$checksumFile = Join-Path $outputDirectory "$artifactName-SHA256SUMS.txt"
$uiProject = Join-Path $repositoryRoot 'src\HardwareDashboard.UI\HardwareDashboard.UI.csproj'
$agentProject = Join-Path $repositoryRoot 'src\HardwareDashboard.Agent\HardwareDashboard.Agent.csproj'
$overlayProject = Join-Path $repositoryRoot 'src\HardwareDashboard.Overlay\HardwareDashboard.Overlay.csproj'

foreach ($target in @($payload, $portableZip, $checksumFile)) {
    if (Test-Path -LiteralPath $target) {
        throw "Release target already exists; refusing to overwrite it: $target"
    }
}

& (Join-Path $PSScriptRoot 'verify-ui-layout.ps1') -Revision $Revision
New-Item -ItemType Directory -Path $payload | Out-Null

& $dotnet publish $uiProject -c Release -f net10.0-windows10.0.17763.0 -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded -o $payload
if ($LASTEXITCODE -ne 0) {
    throw "UI publish failed with exit code $LASTEXITCODE."
}

& $dotnet publish $overlayProject -c Release -f net10.0-windows10.0.17763.0 -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded -o $payload
if ($LASTEXITCODE -ne 0) {
    throw "Overlay publish failed with exit code $LASTEXITCODE."
}

& $dotnet publish $agentProject -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded -o $payload
if ($LASTEXITCODE -ne 0) {
    throw "Agent publish failed with exit code $LASTEXITCODE."
}

$payloadDocuments = @(
    @{ Source = 'LICENSE'; Destination = 'LICENSE' },
    @{ Source = 'NOTICE'; Destination = 'NOTICE' },
    @{ Source = 'THIRD_PARTY.md'; Destination = 'THIRD_PARTY.md' },
    @{ Source = 'LICENSES\PresentMon-MIT.txt'; Destination = 'LICENSES\PresentMon-MIT.txt' },
    @{ Source = 'LICENSES\IBM-Plex-OFL-1.1.txt'; Destination = 'LICENSES\IBM-Plex-OFL-1.1.txt' },
    @{ Source = 'LICENSES\Noto-CJK-OFL-1.1.txt'; Destination = 'LICENSES\Noto-CJK-OFL-1.1.txt' },
    @{ Source = 'docs\font-assets-v1.md'; Destination = 'FONT_ASSETS.md' },
    @{ Source = 'docs\gaming-overlay-plan-v0.1.md'; Destination = 'GAME_HUD.md' },
    @{ Source = 'docs\librehardwaremonitor-integration.md'; Destination = 'librehardwaremonitor-integration.md' },
    @{ Source = "docs\release-notes-v$ReleaseVersion.md"; Destination = 'RELEASE_NOTES.md' },
    @{ Source = 'docs\打开说明.txt'; Destination = '打开说明.txt' }
)

foreach ($document in $payloadDocuments) {
    $destinationPath = Join-Path $payload $document.Destination
    $destinationDirectory = Split-Path -Parent $destinationPath
    if (-not (Test-Path -LiteralPath $destinationDirectory -PathType Container)) {
        New-Item -ItemType Directory -Path $destinationDirectory -Force | Out-Null
    }
    Copy-Item -LiteralPath (Join-Path $repositoryRoot $document.Source) `
        -Destination $destinationPath
}

if ($IncludeReviewEvidence) {
    $uiReview = Join-Path $outputDirectory "$Revision-ui-review"
    $uiReviewPayload = Join-Path $payload 'UI_REVIEW'
    New-Item -ItemType Directory -Path $uiReviewPayload | Out-Null
    foreach ($reviewFile in @('report.json', 'pages-report.json', 'overview-1440x900-zh.png', 'overview-1080x680-en.png', 'SensorsPage-1080x680-en.png', 'SettingsPage-1080x680-en.png', 'PerformancePage-1440x900-en.png')) {
        Copy-Item -LiteralPath (Join-Path $uiReview $reviewFile) -Destination (Join-Path $uiReviewPayload $reviewFile)
    }
    Copy-Item -LiteralPath (Join-Path $repositoryRoot 'docs\ui-layout-verification.md') -Destination (Join-Path $uiReviewPayload 'README.md')
}

# The execution status is revision-specific evidence, not a generic product
# promise. Include it when the source revision provides one so a portable ZIP
# can be reviewed without relying on files outside the archive.
$executionStatus = Join-Path $repositoryRoot "docs\$Revision-execution-status.md"
if (Test-Path -LiteralPath $executionStatus -PathType Leaf) {
    Copy-Item -LiteralPath $executionStatus -Destination (Join-Path $payload 'EXECUTION_STATUS.md')
}

foreach ($requiredFile in @('TuringInsight.exe', 'TuringInsight.Agent.exe', 'TuringInsight.Overlay.exe', 'Tools\PresentMon\PresentMon-2.6.0-x64.exe', 'LICENSES\PresentMon-MIT.txt', 'LICENSES\IBM-Plex-OFL-1.1.txt', 'LICENSES\Noto-CJK-OFL-1.1.txt', 'FONT_ASSETS.md', '打开说明.txt')) {
    if (-not (Test-Path -LiteralPath (Join-Path $payload $requiredFile) -PathType Leaf)) {
        throw "Required portable payload file was not produced: $requiredFile"
    }
}

# Embedded managed symbols are sufficient for release diagnostics. Native package PDB files
# add roughly 100 MB to the portable directory and provide no end-user functionality.
Get-ChildItem -LiteralPath $payload -Recurse -File -Filter '*.pdb' | Remove-Item -Force

$sbomPath = Join-Path $payload 'DEPENDENCIES.json'
& $dotnet list $uiProject package --include-transitive --format json | Out-File -LiteralPath $sbomPath -Encoding utf8
if ($LASTEXITCODE -ne 0) {
    throw "Dependency inventory generation failed with exit code $LASTEXITCODE."
}

if ($RequireSignature -and [string]::IsNullOrWhiteSpace($SigningCertificateThumbprint)) {
    throw 'A signing certificate thumbprint is required for a release that requires Authenticode signing.'
}
if (-not [string]::IsNullOrWhiteSpace($SigningCertificateThumbprint)) {
    $certificate = Get-ChildItem -Path "Cert:\CurrentUser\My\$SigningCertificateThumbprint" -ErrorAction Stop
    foreach ($executable in Get-ChildItem -LiteralPath $payload -File -Filter '*.exe') {
        $signature = Set-AuthenticodeSignature -FilePath $executable.FullName -Certificate $certificate
        if ($signature.Status -ne 'Valid') {
            throw "Authenticode signing failed for $($executable.Name): $($signature.Status)"
        }
    }
}

Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $portableZip

$portableChecksum = (Get-FileHash -Algorithm SHA256 -LiteralPath $portableZip).Hash
[System.IO.File]::WriteAllText(
    $checksumFile,
    "$portableChecksum  $(Split-Path -Leaf $portableZip)$([Environment]::NewLine)",
    [System.Text.UTF8Encoding]::new($false))

Write-Output "Portable directory: $payload"
Write-Output "Portable ZIP: $portableZip"
Write-Output "SHA-256: $checksumFile"
