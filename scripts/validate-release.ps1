[CmdletBinding()]
param(
    [string]$ReleaseVersion,
    [string]$Revision,
    [switch]$RequireSignature
)

$ErrorActionPreference = 'Stop'
$release = & (Join-Path $PSScriptRoot 'read-release-version.ps1')
if (-not $PSBoundParameters.ContainsKey('ReleaseVersion')) { $ReleaseVersion = $release.Version }
if (-not $PSBoundParameters.ContainsKey('Revision')) { $Revision = $release.Revision }
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$outputDirectory = Join-Path $repositoryRoot 'outputs'
$artifactName = "TuringInsight-$ReleaseVersion-win-x64-portable-$Revision"
$portableZip = Join-Path $outputDirectory "$artifactName.zip"
$checksumFile = Join-Path $outputDirectory "$artifactName-SHA256SUMS.txt"
$portableDirectory = Join-Path $outputDirectory $artifactName
$agent = Join-Path $portableDirectory 'TuringInsight.Agent.exe'

function Assert-File([string]$path) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Required release file is missing: $path"
    }
}

function Get-ZipEntries([string]$path) {
    $archive = [System.IO.Compression.ZipFile]::OpenRead($path)
    try {
        return @($archive.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
    }
    finally {
        $archive.Dispose()
    }
}

function Assert-ContainsAll([string[]]$actual, [string[]]$expected, [string]$label) {
    foreach ($item in $expected) {
        if ($actual -notcontains $item) {
            throw "$label is missing '$item'."
        }
    }
}

Assert-File $portableZip
Assert-File $checksumFile
Assert-File $agent

$hashes = @{}
foreach ($line in Get-Content -LiteralPath $checksumFile) {
    if ($line -match '^([A-Fa-f0-9]{64})\s{2}(.+)$') {
        $hashes[$Matches[2]] = $Matches[1].ToUpperInvariant()
    }
}
if (-not $hashes.ContainsKey((Split-Path -Leaf $portableZip))) {
    throw 'Checksum file does not contain the portable release artifact.'
}

$portableHash = (Get-FileHash -LiteralPath $portableZip -Algorithm SHA256).Hash
if ($portableHash -ne $hashes[(Split-Path -Leaf $portableZip)]) {
    throw 'Portable SHA-256 checksum mismatch.'
}

$portableEntries = Get-ZipEntries $portableZip
Assert-ContainsAll $portableEntries @(
    'TuringInsight.exe',
    'TuringInsight.Agent.exe',
    'turing_native.dll',
    'turing_fan_guard.exe',
    'turing_hud.exe',
    'turing_daemon.exe',
    'Tools/PresentMon/PresentMon-2.6.0-x64.exe',
    'LICENSES/PresentMon-MIT.txt',
    'LICENSES/IBM-Plex-OFL-1.1.txt',
    'LICENSES/Noto-CJK-OFL-1.1.txt',
    'FONT_ASSETS.md',
    'GAME_HUD.md',
    'RELEASE_NOTES.md',
    'DEPENDENCIES.json',
    '打开说明.txt') 'Portable ZIP'

foreach ($executable in Get-ChildItem -LiteralPath $portableDirectory -Filter '*.exe') {
    $signature = Get-AuthenticodeSignature -FilePath $executable.FullName
    if ($RequireSignature -and $signature.Status -ne 'Valid') {
        throw "Release executable is not Authenticode-signed: $($executable.Name)"
    }
}

$startInfo = [System.Diagnostics.ProcessStartInfo]::new()
$startInfo.FileName = $agent
$startInfo.Arguments = '--local --once --interval-ms 1000'
$startInfo.UseShellExecute = $false
$startInfo.CreateNoWindow = $true
$startInfo.RedirectStandardOutput = $true
$startInfo.RedirectStandardError = $true
$process = [System.Diagnostics.Process]::Start($startInfo)
$agentOutputTask = $process.StandardOutput.ReadToEndAsync()
$agentErrorTask = $process.StandardError.ReadToEndAsync()
if (-not $process.WaitForExit(15000)) {
    $process.Kill()
    throw 'Agent --once did not exit within 15 seconds.'
}
$agentOutput = $agentOutputTask.GetAwaiter().GetResult()
$agentError = $agentErrorTask.GetAwaiter().GetResult()
if ($process.ExitCode -ne 0) {
    throw "Agent --once failed ($($process.ExitCode)): $agentError"
}
$jsonLine = $agentOutput -split "`r?`n" | Where-Object { $_.TrimStart().StartsWith('{') } | Select-Object -Last 1
if ([string]::IsNullOrWhiteSpace($jsonLine)) {
    throw 'Agent did not emit a JSON snapshot.'
}
$snapshot = $jsonLine | ConvertFrom-Json
if ($snapshot.protocolVersion.major -ne 1 -or
    @($snapshot.devices).Count -eq 0 -or
    @($snapshot.sensors).Count -eq 0 -or
    @($snapshot.readings).Count -eq 0 -or
    @($snapshot.providers).Count -eq 0) {
    throw 'Agent snapshot is structurally incomplete.'
}
if (@($snapshot.providers | Where-Object {
        $_.providerId -match 'simulat' -or $_.name -match 'simulat'
    }).Count -gt 0) {
    throw 'Release validation must use local telemetry providers, not simulation.'
}

$resultPath = Join-Path $outputDirectory "$artifactName-automated-validation.json"
$result = [ordered]@{
    schemaVersion = 5
    releaseVersion = $ReleaseVersion
    revision = $Revision
    packageMode = 'portable-only'
    validatedAtUtc = [DateTimeOffset]::UtcNow
    sha256 = $portableHash
    portableEntriesChecked = $portableEntries.Count
    uiReviewEvidence = 'External build evidence; not bundled in user payload'
    agentOnce = 'PASSED'
    agentProtocol = "$($snapshot.protocolVersion.major).$($snapshot.protocolVersion.minor)"
    agentDevices = @($snapshot.devices).Count
    agentSensors = @($snapshot.sensors).Count
    agentReadings = @($snapshot.readings).Count
    manualChecksRequired = @(
        'Win10/Win11 portable launch, icon, DPI and tray validation',
        'HWiNFO and Task Manager metric comparison',
        'language, minimize preference, selected-backup import and startup persistence',
        'stable chart hover, keyboard navigation, sleep/wake, multi-monitor and 30-minute stability run',
        'PresentMon Performance Log Users consent, sign-out/sign-in, DX11/DX12/Vulkan/OpenGL comparison and anti-cheat per-game validation')
}
[System.IO.File]::WriteAllText(
    $resultPath,
    ($result | ConvertTo-Json -Depth 5),
    [System.Text.UTF8Encoding]::new($false))

Write-Output "Portable release validation passed: $resultPath"
Write-Output "Portable SHA-256: $portableHash"
Write-Output "Agent snapshot: protocol $($snapshot.protocolVersion.major).$($snapshot.protocolVersion.minor), $(@($snapshot.devices).Count) devices, $(@($snapshot.sensors).Count) sensors"
