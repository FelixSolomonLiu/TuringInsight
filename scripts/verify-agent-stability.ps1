[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$AgentPath,
    [Parameter(Mandatory)]
    [string]$ReportPath,
    [ValidateRange(15, 86400)]
    [int]$DurationSeconds = 1800
)

$ErrorActionPreference = 'Stop'
$agent = (Resolve-Path -LiteralPath $AgentPath).Path
$report = [IO.Path]::GetFullPath($ReportPath)
if (Test-Path -LiteralPath $report) {
    throw "Refusing to overwrite the existing stability report: $report"
}

$start = [Diagnostics.ProcessStartInfo]::new($agent)
$start.Arguments = '--local --stream --interval-ms 1000'
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$process = [Diagnostics.Process]::Start($start)
$stderr = $process.StandardError.ReadToEndAsync()
$timer = [Diagnostics.Stopwatch]::StartNew()
$startedAt = [DateTimeOffset]::UtcNow
$frames = 0
$previousSequence = -1L
$lastAt = 0d
$maxGapMs = 0d
$firstPrivateBytes = $null
$maxPrivateBytes = 0L
$maxHandles = 0
$failure = $null
$mainCpuMs = 0d

try {
    while ($timer.Elapsed.TotalSeconds -lt $DurationSeconds) {
        $readDeadline = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(10))
        try {
            $line = $process.StandardOutput.ReadLineAsync($readDeadline.Token).AsTask().GetAwaiter().GetResult()
        } finally {
            $readDeadline.Dispose()
        }

        if ([string]::IsNullOrWhiteSpace($line)) { throw 'The Agent output closed before the requested duration.' }
        $snapshot = $line | ConvertFrom-Json -AsHashtable
        if ($snapshot.protocolVersion.major -ne 1 -or $snapshot.sequence -le $previousSequence) {
            throw 'The Agent stream failed its protocol or sequence check.'
        }
        if (@($snapshot.providers | Where-Object providerId -Match 'simulat').Count -gt 0) {
            throw 'The stability run requires live read-only providers.'
        }

        $at = $timer.Elapsed.TotalMilliseconds
        if ($frames -gt 0) { $maxGapMs = [math]::Max($maxGapMs, $at - $lastAt) }
        $lastAt = $at
        $previousSequence = $snapshot.sequence
        $frames++
        $process.Refresh()
        $privateBytes = $process.PrivateMemorySize64
        if ($null -eq $firstPrivateBytes) { $firstPrivateBytes = $privateBytes }
        $maxPrivateBytes = [math]::Max($maxPrivateBytes, $privateBytes)
        $maxHandles = [math]::Max($maxHandles, $process.HandleCount)
        $mainCpuMs = $process.TotalProcessorTime.TotalMilliseconds
    }
} catch {
    $failure = $_.Exception.Message
} finally {
    if (-not $process.HasExited) { $process.Kill(); [void]$process.WaitForExit(5000) }
    $process.Dispose()
}

$parent = Split-Path -Parent $report
New-Item -ItemType Directory -Path $parent -Force | Out-Null
$result = [ordered]@{
    startedAtUtc = $startedAt
    targetDurationSeconds = $DurationSeconds
    actualDurationSeconds = [math]::Round($timer.Elapsed.TotalSeconds, 1)
    frames = $frames
    maximumInterFrameGapMs = [math]::Round($maxGapMs, 1)
    firstPrivateBytes = $firstPrivateBytes
    maximumPrivateBytes = $maxPrivateBytes
    maximumHandles = $maxHandles
    cpuTimeMs = [math]::Round($mainCpuMs, 1)
    passed = ($null -eq $failure -and $frames -ge 2)
    failure = $failure
}
$result | ConvertTo-Json | Set-Content -LiteralPath $report -Encoding utf8
if (-not $result.passed) { throw "Agent stability run failed. Report: $report" }
Write-Output "Agent stability run passed. Report: $report"
