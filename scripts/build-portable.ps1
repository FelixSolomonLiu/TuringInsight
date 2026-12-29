[CmdletBinding()]
param(
    [string]$ReleaseVersion,
    [string]$Revision,
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$RuntimeIdentifier = 'win-x64',
    [string]$SigningCertificateThumbprint,
    [switch]$RequireSignature,
    [switch]$IncludeReviewEvidence,
    [switch]$FolderOnly
)

$ErrorActionPreference = 'Stop'
$release = & (Join-Path $PSScriptRoot 'read-release-version.ps1')
if (-not $PSBoundParameters.ContainsKey('ReleaseVersion')) { $ReleaseVersion = $release.Version }
if (-not $PSBoundParameters.ContainsKey('Revision')) { $Revision = $release.Revision }

if ([string]::IsNullOrWhiteSpace($ReleaseVersion) -or [string]::IsNullOrWhiteSpace($Revision)) {
    throw 'ReleaseVersion and Revision are required.'
}
if ($Revision -notmatch '^r(?<number>\d+)$') {
    throw 'Revision must be r followed by a numeric build number.'
}
$revisionNumber = [int]$Matches.number
if ($revisionNumber -gt 65535) {
    throw 'Revision exceeds the Windows file-version component limit.'
}
$fileVersion = "$ReleaseVersion.$revisionNumber"
$informationalVersion = "$ReleaseVersion+$Revision"

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$outputDirectory = Join-Path $repositoryRoot 'outputs'
$bundledDotnet = Join-Path $repositoryRoot '.tooling\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $bundledDotnet -PathType Leaf) { $bundledDotnet } else { 'dotnet' }
$artifactName = "TuringInsight-$ReleaseVersion-$RuntimeIdentifier-portable-$Revision"
$payload = Join-Path $outputDirectory $artifactName
$portableZip = Join-Path $outputDirectory "$artifactName.zip"
$checksumFile = Join-Path $outputDirectory "$artifactName-SHA256SUMS.txt"
$uiProject = Join-Path $repositoryRoot 'src\HardwareDashboard.UI\HardwareDashboard.UI.csproj'
$agentProject = Join-Path $repositoryRoot 'src\HardwareDashboard.Agent\HardwareDashboard.Agent.csproj'

foreach ($target in @($payload, $portableZip, $checksumFile)) {
    if (Test-Path -LiteralPath $target) {
        throw "Release target already exists; refusing to overwrite it: $target"
    }
}

$isArm64 = $RuntimeIdentifier -eq 'win-arm64'
if (-not $isArm64) {
    & (Join-Path $PSScriptRoot 'verify-ui-layout.ps1') -Revision $Revision
    & (Join-Path $PSScriptRoot 'build-native.ps1') -Configuration Release -Architecture x64 -RunTests:$true
} else {
    try {
        & (Join-Path $PSScriptRoot 'build-native.ps1') -Configuration Release -Architecture ARM64 -RunTests:$false
    } catch {
        Write-Warning "ARM64 C++20 cross-compilation toolchain unavailable ($($_.Exception.Message)); continuing with managed fallback."
    }
}
New-Item -ItemType Directory -Path $payload | Out-Null

# A self-contained publish has a different dependency graph from the solution
# build. Keep its runtime-specific lock files under obj instead of replacing
# the source lock files used by CI and the AI handoff.
# Use PublishSingleFile=false so UI, Overlay, and Agent share a single .NET 10
# runtime directory instead of duplicating the runtime three times.
$publishLock = "-p:NuGetLockFilePath=obj/packages.$RuntimeIdentifier-publish.lock.json"

& $dotnet publish $uiProject -c Release -f net10.0-windows -r $RuntimeIdentifier --self-contained true `
    -p:PublishSingleFile=false -p:DebugType=embedded `
    $publishLock `
    "-p:Version=$ReleaseVersion" "-p:FileVersion=$fileVersion" "-p:InformationalVersion=$informationalVersion" -o $payload
if ($LASTEXITCODE -ne 0) {
    throw "UI publish failed with exit code $LASTEXITCODE."
}

& $dotnet publish $agentProject -c Release -r $RuntimeIdentifier --self-contained true `
    -p:PublishSingleFile=false -p:DebugType=embedded `
    $publishLock `
    "-p:Version=$ReleaseVersion" "-p:FileVersion=$fileVersion" "-p:InformationalVersion=$informationalVersion" -o $payload
if ($LASTEXITCODE -ne 0) {
    throw "Agent publish failed with exit code $LASTEXITCODE."
}

$nativeOutDir = if ($isArm64) { Join-Path $repositoryRoot 'native\build-arm64\Release' } else { Join-Path $repositoryRoot 'native\build\Release' }
foreach ($nativeBinary in @('turing_native.dll', 'turing_fan_guard.exe', 'turing_hud.exe', 'turing_daemon.exe')) {
    $nativePath = Join-Path $nativeOutDir $nativeBinary
    if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) {
        if ($isArm64) { continue }
        throw "Required native binary was not produced: $nativePath"
    }
    Copy-Item -LiteralPath $nativePath -Destination (Join-Path $payload $nativeBinary) -Force
}

# The verifier host and the packaged runtime can differ. Check each self-contained
# payload's generated runtime configuration, rather than assuming the SDK pin won.
$runtimeManifest = foreach ($runtime in @(
    @{ Executable = 'TuringInsight.exe'; Config = "src\HardwareDashboard.UI\bin\Release\net10.0-windows\$RuntimeIdentifier\TuringInsight.runtimeconfig.json" },
    @{ Executable = 'TuringInsight.Agent.exe'; Config = "src\HardwareDashboard.Agent\bin\Release\net10.0\$RuntimeIdentifier\TuringInsight.Agent.runtimeconfig.json" }
)) {
    $runtimeOptions = (Get-Content -Raw -LiteralPath (Join-Path $repositoryRoot $runtime.Config) | ConvertFrom-Json).runtimeOptions
    $frameworks = @($runtimeOptions.includedFrameworks)
    $core = @($frameworks | Where-Object name -eq 'Microsoft.NETCore.App')
    if ($core.Count -ne 1 -or [version]$core[0].version -lt [version]'10.0.16') {
        throw "$($runtime.Executable) does not bundle a runtime containing the COM wrapper fix."
    }
    [pscustomobject]@{ Executable = $runtime.Executable; IncludedFrameworks = $frameworks }
}
$runtimeManifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $payload 'RUNTIME_MANIFEST.json') -Encoding utf8

$payloadDocuments = @(
    @{ Source = 'src\HardwareDashboard.UI\Assets\turing-insight-logo.svg'; Destination = 'BRAND\logo.svg' },
    @{ Source = 'src\HardwareDashboard.UI\Assets\turing-insight-logo-tray.svg'; Destination = 'BRAND\logo-tray.svg' },
    @{ Source = 'docs\images\logo-white.svg'; Destination = 'BRAND\logo-white.svg' },
    @{ Source = 'docs\images\logo-black.svg'; Destination = 'BRAND\logo-black.svg' },
    @{ Source = 'src\HardwareDashboard.UI\Assets\turing-insight-logo.png'; Destination = 'BRAND\logo.png' },
    @{ Source = 'docs\design\logo-01.1-comparison.png'; Destination = 'BRAND\comparison.png' },
    @{ Source = 'docs\design\logo-01.1-match-report.json'; Destination = 'BRAND\match-report.json' },
    @{ Source = 'LICENSE'; Destination = 'LICENSE' },
    @{ Source = 'NOTICE'; Destination = 'NOTICE' },
    @{ Source = 'THIRD_PARTY.md'; Destination = 'THIRD_PARTY.md' },
    @{ Source = 'LICENSES\PresentMon-MIT.txt'; Destination = 'LICENSES\PresentMon-MIT.txt' },
    @{ Source = 'LICENSES\Lucide-ISC.txt'; Destination = 'LICENSES\Lucide-ISC.txt' },
    @{ Source = 'LICENSES\IBM-Plex-OFL-1.1.txt'; Destination = 'LICENSES\IBM-Plex-OFL-1.1.txt' },
    @{ Source = 'LICENSES\Noto-CJK-OFL-1.1.txt'; Destination = 'LICENSES\Noto-CJK-OFL-1.1.txt' },
    @{ Source = 'docs\font-assets-v1.md'; Destination = 'FONT_ASSETS.md' },
    @{ Source = 'docs\gaming-overlay-plan-v0.1.md'; Destination = 'GAME_HUD.md' },
    @{ Source = 'docs\librehardwaremonitor-integration.md'; Destination = 'librehardwaremonitor-integration.md' },
    @{ Source = 'docs\taskbar-overview-and-fan-control-r124.md'; Destination = 'TASKBAR_AND_FAN_STATUS.md' },
    @{ Source = "docs\release-notes-v$ReleaseVersion.md"; Destination = 'RELEASE_NOTES.md' },
    @{ Source = ('docs\' + ([string]::Concat([char]0x6253, [char]0x5F00, [char]0x8BF4, [char]0x660E, '.txt'))); Destination = ([string]::Concat([char]0x6253, [char]0x5F00, [char]0x8BF4, [char]0x660E, '.txt')) }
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
    foreach ($reviewFile in @('ThermalPage-1440x900-zh.png', 'ThermalTrends-1440x900-zh.png', 'ThermalTrends-1080x680-en.png', 'fan-control-report.json', 'fan-control-1440-zh.png', 'fan-control-1080-en.png', 'font-report.json', 'report.json', 'pages-report.json', 'quick-overview-report.json', 'quick-overview-a-zh.png', 'quick-overview-a-en.png', 'quick-overview-b-zh.png', 'quick-overview-b-en.png', 'taskbar-overview-zh.png', 'taskbar-overview-en.png', 'overview-1440x900-zh.png', 'overview-1080x680-en.png', 'SensorsPage-1080x680-en.png', 'SettingsPage-1080x680-en.png', 'PerformancePage-1440x900-en.png')) {
        Copy-Item -LiteralPath (Join-Path $uiReview $reviewFile) -Destination (Join-Path $uiReviewPayload $reviewFile)
    }
    foreach ($memoryReport in @('font-memory-report.json', 'page-memory-report.json', 'sensor-refresh-memory-report.json', 'com-wrapper-memory-report.json')) {
        Copy-Item -LiteralPath (Join-Path $uiReview $memoryReport) -Destination (Join-Path $uiReviewPayload $memoryReport)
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

$requiredPayloadFiles = @('TuringInsight.exe', 'TuringInsight.Agent.exe', 'Tools\PresentMon\PresentMon-2.6.0-x64.exe', 'LICENSES\PresentMon-MIT.txt', 'LICENSES\Lucide-ISC.txt', 'LICENSES\IBM-Plex-OFL-1.1.txt', 'LICENSES\Noto-CJK-OFL-1.1.txt', 'FONT_ASSETS.md', '打开说明.txt')
if (-not $isArm64) {
    $requiredPayloadFiles += @('turing_native.dll', 'turing_fan_guard.exe', 'turing_hud.exe', 'turing_daemon.exe')
}
foreach ($requiredFile in $requiredPayloadFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $payload $requiredFile) -PathType Leaf)) {
        throw "Required portable payload file was not produced: $requiredFile"
    }
}

foreach ($executableName in @('TuringInsight.exe', 'TuringInsight.Agent.exe')) {
    $actualVersion = (Get-Item -LiteralPath (Join-Path $payload $executableName)).VersionInfo.FileVersion
    if ($actualVersion -ne $fileVersion) {
        throw "$executableName has embedded version $actualVersion; expected $fileVersion."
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
    $signTargets = @()
    $signTargets += Get-ChildItem -LiteralPath $payload -Recurse -File | Where-Object { $_.Extension -in '.exe', '.dll' -and ($_.Name -like 'Turing*' -or $_.Name -like 'turing_*' -or $_.Name -like 'PresentMon*') }
    foreach ($target in $signTargets) {
        $signature = Set-AuthenticodeSignature -FilePath $target.FullName -Certificate $certificate
        if ($signature.Status -ne 'Valid') {
            throw "Authenticode signing failed for $($target.Name): $($signature.Status)"
        }
    }
}

if ($FolderOnly) {
    Write-Output "Portable directory: $payload"
    return
}

# Compress-Archive can encode non-ASCII names with the active console code page.
# The portable payload deliberately includes Chinese quick-start guidance, so use
# System.IO.Compression instead: it writes UTF-8 ZIP entry names consistently on
# Chinese, English, Win10, and Win11 machines.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $payload,
    $portableZip,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)

$portableChecksum = (Get-FileHash -Algorithm SHA256 -LiteralPath $portableZip).Hash
[System.IO.File]::WriteAllText(
    $checksumFile,
    "$portableChecksum  $(Split-Path -Leaf $portableZip)$([Environment]::NewLine)",
    [System.Text.UTF8Encoding]::new($false))

Write-Output "Portable directory: $payload"
Write-Output "Portable ZIP: $portableZip"
Write-Output "SHA-256: $checksumFile"
