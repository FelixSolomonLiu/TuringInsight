param(
    [ValidatePattern('^r[0-9]{1,5}(-ai-integration)?$')]
    [string]$Revision,
    [string]$OutputRoot = "outputs"
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\")).Path
$release = & (Join-Path $PSScriptRoot 'read-release-version.ps1')
$releaseRevision = if ($PSBoundParameters.ContainsKey('Revision')) { $Revision -replace '-ai-integration$', '' } else { $release.Revision }
if ($releaseRevision -ne $release.Revision) {
    throw "The working source is $($release.Revision). Package that revision or build from the corresponding checkout."
}
$packageName = "turinginsight-ai-integration-$releaseRevision"
$packageRoot = Join-Path $repoRoot (Join-Path $OutputRoot $packageName)
$sourceRoot = Join-Path $packageRoot "source"
$zipPath = Join-Path $repoRoot (Join-Path $OutputRoot "$packageName.zip")

if ((Test-Path -LiteralPath $packageRoot) -or (Test-Path -LiteralPath $zipPath) -or
    (Test-Path -LiteralPath "$zipPath.sha256")) {
    throw "Release target already exists; refusing to overwrite it: $packageRoot"
}

$evidenceSource = Join-Path $repoRoot "outputs\$releaseRevision-ui-review"
foreach ($reportName in @('report.json', 'pages-report.json', 'quick-overview-report.json')) {
    $reportPath = Join-Path $evidenceSource $reportName
    $report = Get-Content -Raw -LiteralPath $reportPath | ConvertFrom-Json -AsHashtable
    if (-not $report.passed -or ($reportName -ne 'quick-overview-report.json' -and $report.sourceFiles.Count -eq 0)) {
        throw "Missing or failed UI verification evidence: $reportPath"
    }
    $reportSources = $report.sourceFiles ?? @{}
    foreach ($sourceFile in $reportSources.GetEnumerator()) {
        $currentHash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $repoRoot $sourceFile.Key)).Hash
        if ($currentHash -ne $sourceFile.Value) {
            throw "UI evidence is stale for $($sourceFile.Key). Run verify-ui-layout.ps1 before packaging."
        }
    }
}
New-Item -ItemType Directory -Path $sourceRoot -Force | Out-Null

$include = @(
    ".github", "docs", "installer", "LICENSES", "native", "packaging", "scripts", "src", "tests", "tools",
    "CONTRIBUTING.md", "Directory.Build.props", "global.json", "HardwareDashboard.sln", "LICENSE", "NOTICE",
    "NuGet.config", "README.md", "SECURITY.md", "THIRD_PARTY.md"
)
$exclude = @("bin", "obj", ".vs", "TestResults", "work")

foreach ($entry in $include) {
    $source = Join-Path $repoRoot $entry
    if (-not (Test-Path -LiteralPath $source)) { continue }
    $destination = Join-Path $sourceRoot $entry
    if (Test-Path -LiteralPath $source -PathType Container) {
        New-Item -ItemType Directory -Path $destination -Force | Out-Null
        $excludedDirectories = Get-ChildItem -LiteralPath $source -Directory -Recurse -Force |
            Where-Object { $exclude -contains $_.Name } |
            Select-Object -ExpandProperty FullName
        $robocopyArgs = @($source, $destination, "/E")
        if ($excludedDirectories.Count -gt 0) {
            $robocopyArgs += "/XD"
            $robocopyArgs += $excludedDirectories
        }
        & robocopy @robocopyArgs | Out-Null
        if ($LASTEXITCODE -gt 7) {
            throw "Robocopy failed for $entry with exit code $LASTEXITCODE."
        }
    } else {
        Copy-Item -LiteralPath $source -Destination $destination -Force
    }
}

Copy-Item -LiteralPath $evidenceSource -Destination (Join-Path $packageRoot "ui-review-evidence") -Recurse -Force

$manifest = Get-Content -LiteralPath (Join-Path $sourceRoot "docs\ai-integration\manifest.json") -Raw |
    ConvertFrom-Json -AsHashtable
$manifest['packageRevision'] = $releaseRevision
$manifest['productVersion'] = $release.Version
$manifest['generatedUtc'] = [DateTimeOffset]::UtcNow.ToString('O')
$manifest['sourceFiles'] = [ordered]@{}
foreach ($file in Get-ChildItem -LiteralPath $sourceRoot -File -Recurse -Force | Sort-Object FullName) {
    $relative = [IO.Path]::GetRelativePath($sourceRoot, $file.FullName).Replace('\', '/')
    $manifest['sourceFiles'][$relative] = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash
}
$manifest | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $packageRoot "MANIFEST.json") -Encoding utf8
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($packageRoot, $zipPath, [IO.Compression.CompressionLevel]::Optimal, $false)
$checksum = (Get-FileHash -Algorithm SHA256 -LiteralPath $zipPath).Hash
"$checksum  $(Split-Path -Leaf $zipPath)" | Set-Content -LiteralPath "$zipPath.sha256" -Encoding utf8
Write-Output "Created $zipPath"
