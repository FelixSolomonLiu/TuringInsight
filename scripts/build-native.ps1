[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [ValidateSet('x64', 'ARM64')]
    [string]$Architecture = 'x64',
    [switch]$RunTests = $true
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$nativeDir = Join-Path $repo 'native'
$buildDir = if ($Architecture -eq 'x64') { Join-Path $nativeDir 'build' } else { Join-Path $nativeDir "build-$($Architecture.ToLowerInvariant())" }

$cmake = Get-Command cmake.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
if (-not $cmake) {
    $vsCmake = Get-ChildItem "${env:ProgramFiles(x86)}\Microsoft Visual Studio" -Filter 'cmake.exe' -Recurse -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
    $cmake = $vsCmake
}
if (-not $cmake) {
    throw 'CMake not found. Install VS 2022 C++ Build Tools or CMake.'
}

$configureArgs = @('-S', $nativeDir, '-B', $buildDir)
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$generator = $null
if (Test-Path -LiteralPath $vswhere -PathType Leaf) {
    $vcComponent = if ($Architecture -eq 'ARM64') { 'Microsoft.VisualStudio.Component.VC.Tools.ARM64' } else { 'Microsoft.VisualStudio.Component.VC.Tools.x86.x64' }
    $vsMajor = (& $vswhere -latest -products * -requires $vcComponent -property installationVersion 2>$null | Select-Object -First 1)
    if ($vsMajor -match '^(?<major>\d+)\.') {
        $generator = switch ([int]$Matches.major) {
            18 { 'Visual Studio 18 2026' }
            17 { 'Visual Studio 17 2022' }
            16 { 'Visual Studio 16 2019' }
            default { $null }
        }
    }
}
if ($generator) {
    $configureArgs += @('-G', $generator, '-A', $Architecture)
} elseif ($cmake -match '2026') {
    $configureArgs += @('-G', 'Visual Studio 18 2026', '-A', $Architecture)
} elseif ($cmake -match '2022') {
    $configureArgs += @('-G', 'Visual Studio 17 2022', '-A', $Architecture)
} else {
    $configureArgs += @('-A', $Architecture)
}

Write-Host "Configuring native C++20 with: $cmake $($configureArgs -join ' ')"
& $cmake @configureArgs
if ($LASTEXITCODE -ne 0) { throw "CMake configure failed ($LASTEXITCODE)." }

& $cmake --build $buildDir --config $Configuration --parallel
if ($LASTEXITCODE -ne 0) { throw "CMake build failed ($LASTEXITCODE)." }

if ($RunTests) {
    $ctest = Join-Path (Split-Path -Parent $cmake) 'ctest.exe'
    & $ctest --test-dir $buildDir -C $Configuration --output-on-failure
    if ($LASTEXITCODE -ne 0) { throw "CTest failed ($LASTEXITCODE)." }
}

$outDir = Join-Path $buildDir $Configuration
Get-ChildItem $outDir -File | Where-Object { $_.Extension -in '.dll','.exe' } |
    Select-Object Name, @{N='KB';E={[math]::Round($_.Length/1KB,1)}} | Format-Table -AutoSize
