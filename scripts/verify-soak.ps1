[CmdletBinding()]
param(
    [string]$ExecutablePath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'outputs\TuringInsight-latest-live\TuringInsight.exe'),
    [int]$DurationSeconds = 180,
    [int]$SampleIntervalSeconds = 10,
    [double]$MaxHandleGrowth = 40,
    [double]$MaxPrivateMbGrowthAfterWarmup = 30
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $ExecutablePath -PathType Leaf)) {
    throw "Executable not found: $ExecutablePath"
}
if ($DurationSeconds -lt 30) {
    throw 'DurationSeconds must be at least 30.'
}

$workDir = Split-Path -Parent $ExecutablePath
$proc = Start-Process -FilePath $ExecutablePath -WorkingDirectory $workDir -PassThru
$samples = @()
try {
    $elapsed = 0
    while ($elapsed -lt $DurationSeconds) {
        Start-Sleep -Seconds $SampleIntervalSeconds
        $elapsed += $SampleIntervalSeconds
        $proc.Refresh()
        if ($proc.HasExited) {
            throw "Process exited prematurely at ${elapsed}s with code $($proc.ExitCode)."
        }
        $sample = [pscustomobject]@{
            ElapsedSec = $elapsed
            PrivateMb  = [math]::Round($proc.PrivateMemorySize64 / 1MB, 1)
            WorkingMb  = [math]::Round($proc.WorkingSet64 / 1MB, 1)
            Handles    = $proc.HandleCount
            Threads    = $proc.Threads.Count
        }
        $samples += $sample
        Write-Output ("t={0,4}s  PM={1,6:0.0} MB  WS={2,6:0.0} MB  Handles={3,5}  Threads={4,3}" -f `
            $sample.ElapsedSec, $sample.PrivateMb, $sample.WorkingMb, $sample.Handles, $sample.Threads)
    }
}
finally {
    if (-not $proc.HasExited) {
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    }
    Get-Process -Name 'TuringInsight.Agent','turing_hud' -ErrorAction SilentlyContinue |
        Stop-Process -Force -ErrorAction SilentlyContinue
}

# Compare steady-state samples after the first 20 s warm-up window.
$steady = @($samples | Where-Object { $_.ElapsedSec -ge 20 })
if ($steady.Count -lt 2) {
    $steady = $samples
}
$first = $steady[0]
$last = $steady[-1]
$pmDelta = [math]::Round($last.PrivateMb - $first.PrivateMb, 1)
$handleDelta = $last.Handles - $first.Handles

Write-Output "Steady-state delta ($($first.ElapsedSec)s -> $($last.ElapsedSec)s): PM ${pmDelta} MB, Handles ${handleDelta}"
if ($handleDelta -gt $MaxHandleGrowth) {
    throw "Handle growth exceeded threshold: +$handleDelta > $MaxHandleGrowth"
}
if ($pmDelta -gt $MaxPrivateMbGrowthAfterWarmup) {
    throw "Private memory growth exceeded threshold: +$pmDelta MB > $MaxPrivateMbGrowthAfterWarmup MB"
}
Write-Output 'SOAK_PASS'
