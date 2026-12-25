[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$RunTests = $true
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$nativeDir = Join-Path $repo 'native'
$buildDir = Join-Path $nativeDir 'build'

$cmake = Get-Command cmake.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
if (-not $cmake) {
    $vsCmake = Get-ChildItem "${env:ProgramFiles(x86)}\Microsoft Visual Studio" -Filter 'cmake.exe' -Recurse -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
    $cmake = $vsCmake
}
if (-not $cmake) {
    throw 'CMake not found. Install VS 2022 C++ Build Tools or CMake.'
}

& $cmake -S $nativeDir -B $buildDir -G 'Visual Studio 17 2022' -A x64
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
