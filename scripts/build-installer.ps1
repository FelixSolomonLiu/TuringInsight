[CmdletBinding()]
param(
    [string]$ReleaseVersion,
    [string]$Revision,
    [string]$ArtifactSuffix,
    [string]$SigningCertificateThumbprint,
    [switch]$RequireSignature
)

$ErrorActionPreference = 'Stop'
$release = & (Join-Path $PSScriptRoot 'read-release-version.ps1')
if (-not $PSBoundParameters.ContainsKey('ReleaseVersion')) { $ReleaseVersion = $release.Version }
if (-not $PSBoundParameters.ContainsKey('Revision')) { $Revision = $release.Revision }

if ([string]::IsNullOrWhiteSpace($ReleaseVersion) -or [string]::IsNullOrWhiteSpace($Revision)) {
    throw 'ReleaseVersion and Revision are required.'
}
if ($ReleaseVersion -notmatch '^\d+\.\d+\.\d+$' -or $Revision -notmatch '^r(?<number>\d{1,5})$') {
    throw 'ReleaseVersion and Revision must be numeric, for example 1.3.3 and r145.'
}
$fileVersion = "$ReleaseVersion.$([int]$Matches.number)"
if ($ArtifactSuffix -and $ArtifactSuffix -notmatch '^[a-z0-9][a-z0-9-]{0,31}$') {
    throw 'ArtifactSuffix must be lowercase letters, digits, or hyphens.'
}

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$outputDirectory = Join-Path $repositoryRoot 'outputs'
$portableName = "TuringInsight-$ReleaseVersion-win-x64-portable-$Revision"
$payload = Join-Path $outputDirectory $portableName
$setupName = "TuringInsight-$ReleaseVersion-win-x64-setup-$Revision"
if ($ArtifactSuffix) {
    $setupName += "-$ArtifactSuffix"
}
$setupExe = Join-Path $outputDirectory "$setupName.exe"
$checksumFile = Join-Path $outputDirectory "$setupName-SHA256SUMS.txt"
$icon = Join-Path $repositoryRoot 'src\HardwareDashboard.UI\Assets\turing-insight-logo.ico'
$setupScript = Join-Path $repositoryRoot 'installer\TuringInsight.iss'

foreach ($target in @($setupExe, $checksumFile)) {
    if (Test-Path -LiteralPath $target) {
        throw "Release target already exists; refusing to overwrite it: $target"
    }
}

if (-not (Test-Path -LiteralPath $payload -PathType Container)) {
    Write-Output "Portable payload is missing; building $portableName first."
    & (Join-Path $PSScriptRoot 'build-portable.ps1') -ReleaseVersion $ReleaseVersion -Revision $Revision -SigningCertificateThumbprint $SigningCertificateThumbprint -RequireSignature:$RequireSignature
    if ($LASTEXITCODE -ne 0) {
        throw "Portable build failed with exit code $LASTEXITCODE."
    }
}

foreach ($requiredFile in @(
    'TuringInsight.exe',
    'TuringInsight.Agent.exe',
    'turing_native.dll',
    'turing_fan_guard.exe',
    'turing_hud.exe',
    'turing_daemon.exe',
    'Tools\PresentMon\PresentMon-2.6.0-x64.exe',
    'LICENSE',
    'NOTICE',
    'THIRD_PARTY.md',
    'LICENSES\PresentMon-MIT.txt',
    'LICENSES\Lucide-ISC.txt')) {
    $requiredPath = Join-Path $payload $requiredFile
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "Required installer payload file is missing: $requiredPath"
    }
}

foreach ($executable in @('TuringInsight.exe', 'TuringInsight.Agent.exe')) {
    $actualVersion = (Get-Item -LiteralPath (Join-Path $payload $executable)).VersionInfo.FileVersion
    if ($actualVersion -ne $fileVersion) {
        throw "Cannot package $executable version $actualVersion as $fileVersion."
    }
}

if (-not (Test-Path -LiteralPath $icon -PathType Leaf)) {
    throw "Installer icon is missing: $icon"
}
if (-not (Test-Path -LiteralPath $setupScript -PathType Leaf)) {
    throw "Installer script is missing: $setupScript"
}

$iscc = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
if (-not $iscc) {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )
    $iscc = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
}
if (-not $iscc) {
    throw 'ISCC.exe was not found. Install Inno Setup 6 before building the guided EXE installer.'
}

if ($RequireSignature -and [string]::IsNullOrWhiteSpace($SigningCertificateThumbprint)) {
    throw 'A certificate thumbprint is required when RequireSignature is set.'
}

$compilerArguments = @(
    "/DReleaseVersion=$ReleaseVersion",
    "/DRevision=$Revision",
    "/DFileVersion=$fileVersion",
    "/DPayloadDir=$payload",
    "/DOutputDir=$outputDirectory",
    "/DSetupBaseName=$setupName",
    "/DIconFile=$icon",
    $setupScript
)
& $iscc @compilerArguments
if ($LASTEXITCODE -ne 0) {
    throw "Installer compilation failed with exit code $LASTEXITCODE."
}
if (-not (Test-Path -LiteralPath $setupExe -PathType Leaf)) {
    throw "Installer compiler did not produce the expected setup EXE: $setupExe"
}
$setupVersion = (Get-Item -LiteralPath $setupExe).VersionInfo
if ($setupVersion.FileVersionRaw.ToString() -ne $fileVersion -or
    $setupVersion.ProductVersion.Trim() -ne "$ReleaseVersion+$Revision") {
    throw "Installer version metadata does not match $fileVersion ($ReleaseVersion+$Revision)."
}

if (-not [string]::IsNullOrWhiteSpace($SigningCertificateThumbprint)) {
    $certificate = Get-ChildItem -Path "Cert:\CurrentUser\My\$SigningCertificateThumbprint" -ErrorAction Stop
    $signature = Set-AuthenticodeSignature -FilePath $setupExe -Certificate $certificate
    if ($signature.Status -ne 'Valid') {
        throw "Setup EXE signing failed: $($signature.Status)"
    }
}

$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $setupExe).Hash
[System.IO.File]::WriteAllText(
    $checksumFile,
    "$hash  $(Split-Path -Leaf $setupExe)$([Environment]::NewLine)",
    [System.Text.UTF8Encoding]::new($false))

Write-Output "Installer EXE: $setupExe"
Write-Output "SHA-256: $checksumFile"
Write-Output "Signature: $((Get-AuthenticodeSignature -LiteralPath $setupExe).Status)"
