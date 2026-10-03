[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [int]$TargetProcessId,
    [ValidateRange(1, 1440)]
    [int]$DurationMinutes = 30,
    [ValidateRange(1, 60)]
    [int]$SampleSeconds = 5,
    [Parameter(Mandatory = $true)]
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$startedAt = [DateTimeOffset]::UtcNow
$deadline = $startedAt.AddMinutes($DurationMinutes)
$samples = [System.Collections.Generic.List[object]]::new()
$exitReason = 'DURATION_COMPLETED'

while ([DateTimeOffset]::UtcNow -lt $deadline) {
    $process = Get-Process -Id $TargetProcessId -ErrorAction SilentlyContinue
    if ($null -eq $process) {
        $exitReason = 'PROCESS_EXITED'
        break
    }

    $samples.Add([ordered]@{
        capturedAtUtc = [DateTimeOffset]::UtcNow
        workingSetBytes = [long]$process.WorkingSet64
        privateMemoryBytes = [long]$process.PrivateMemorySize64
        handleCount = [int]$process.HandleCount
        threadCount = [int]$process.Threads.Count
        totalProcessorTimeMs = [double]$process.TotalProcessorTime.TotalMilliseconds
        responding = [bool]$process.Responding
    })
    Start-Sleep -Seconds $SampleSeconds
}

$finishedAt = [DateTimeOffset]::UtcNow
$workingSets = @($samples | ForEach-Object { $_.workingSetBytes })
$privateBytes = @($samples | ForEach-Object { $_.privateMemoryBytes })
$handles = @($samples | ForEach-Object { $_.handleCount })
$threads = @($samples | ForEach-Object { $_.threadCount })
$payload = [ordered]@{
    schemaVersion = 1
    processName = 'TuringInsight'
    processId = $TargetProcessId
    startedAtUtc = $startedAt
    finishedAtUtc = $finishedAt
    requestedDurationMinutes = $DurationMinutes
    sampleIntervalSeconds = $SampleSeconds
    sampleCount = $samples.Count
    exitReason = $exitReason
    allSamplesResponding = -not ($samples | Where-Object { -not $_.responding })
    summary = [ordered]@{
        firstWorkingSetBytes = if ($workingSets.Count) { $workingSets[0] } else { $null }
        lastWorkingSetBytes = if ($workingSets.Count) { $workingSets[-1] } else { $null }
        maximumWorkingSetBytes = if ($workingSets.Count) { ($workingSets | Measure-Object -Maximum).Maximum } else { $null }
        firstPrivateMemoryBytes = if ($privateBytes.Count) { $privateBytes[0] } else { $null }
        lastPrivateMemoryBytes = if ($privateBytes.Count) { $privateBytes[-1] } else { $null }
        maximumPrivateMemoryBytes = if ($privateBytes.Count) { ($privateBytes | Measure-Object -Maximum).Maximum } else { $null }
        firstHandleCount = if ($handles.Count) { $handles[0] } else { $null }
        lastHandleCount = if ($handles.Count) { $handles[-1] } else { $null }
        maximumHandleCount = if ($handles.Count) { ($handles | Measure-Object -Maximum).Maximum } else { $null }
        firstThreadCount = if ($threads.Count) { $threads[0] } else { $null }
        lastThreadCount = if ($threads.Count) { $threads[-1] } else { $null }
        maximumThreadCount = if ($threads.Count) { ($threads | Measure-Object -Maximum).Maximum } else { $null }
    }
    samples = $samples
}

$fullOutputPath = [System.IO.Path]::GetFullPath($OutputPath)
$outputDirectory = Split-Path -Parent $fullOutputPath
if ([string]::IsNullOrWhiteSpace($outputDirectory)) {
    throw 'OutputPath must have a parent directory.'
}

New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$temporaryPath = $fullOutputPath + '.tmp'
[System.IO.File]::WriteAllText(
    $temporaryPath,
    ($payload | ConvertTo-Json -Depth 6),
    [System.Text.UTF8Encoding]::new($false))
Move-Item -LiteralPath $temporaryPath -Destination $fullOutputPath -Force
