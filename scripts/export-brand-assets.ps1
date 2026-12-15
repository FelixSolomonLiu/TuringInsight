[CmdletBinding()]
param(
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\src\HardwareDashboard.UI\Assets\turing-insight-logo.ico'),
    [string]$PngPath = (Join-Path $PSScriptRoot '..\src\HardwareDashboard.UI\Assets\turing-insight-logo.png')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assets = Join-Path $PSScriptRoot '..\src\HardwareDashboard.UI\Assets'
$invariant = [Globalization.CultureInfo]::InvariantCulture
$master = [xml](Get-Content -LiteralPath (Join-Path $assets 'turing-insight-logo.svg') -Raw)
$tray = [xml](Get-Content -LiteralPath (Join-Path $assets 'turing-insight-logo-tray.svg') -Raw)

function ConvertTo-BrandPath([string]$data) {
    $tokens = [regex]::Matches($data, '[MCZ]|-?\d+(?:\.\d+)?')
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $index = 0
    $current = [Drawing.PointF]::Empty
    while ($index -lt $tokens.Count) {
        $command = $tokens[$index++].Value
        switch ($command) {
            'M' {
                $x = [single]::Parse($tokens[$index++].Value, $invariant)
                $y = [single]::Parse($tokens[$index++].Value, $invariant)
                $current = [Drawing.PointF]::new($x, $y)
                $path.StartFigure()
            }
            'C' {
                $values = @()
                for ($j = 0; $j -lt 6; $j++) { $values += [single]::Parse($tokens[$index++].Value, $invariant) }
                $path.AddBezier($current, [Drawing.PointF]::new($values[0], $values[1]),
                    [Drawing.PointF]::new($values[2], $values[3]), [Drawing.PointF]::new($values[4], $values[5]))
                $current = [Drawing.PointF]::new($values[4], $values[5])
            }
            'Z' { $path.CloseFigure() }
            default { $path.Dispose(); throw "Unsupported SVG path command: $command" }
        }
    }
    return ,$path
}

function New-BrandBrush([xml]$document, [string]$fill) {
    if ($fill -notmatch '^url\(#(.+)\)$') {
        return [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($fill))
    }
    $id = $Matches[1]
    $gradient = $document.SelectSingleNode("//*[local-name()='linearGradient' and @id='$id']")
    if ($null -eq $gradient) { throw "Missing SVG gradient: $id" }
    $brush = [Drawing.Drawing2D.LinearGradientBrush]::new(
        [Drawing.PointF]::new([single]$gradient.x1, [single]$gradient.y1),
        [Drawing.PointF]::new([single]$gradient.x2, [single]$gradient.y2),
        [Drawing.Color]::White, [Drawing.Color]::Cyan)
    $stops = @($gradient.SelectNodes("*[local-name()='stop']"))
    $blend = [Drawing.Drawing2D.ColorBlend]::new($stops.Count)
    $blend.Colors = [Drawing.Color[]]@($stops | ForEach-Object { [Drawing.ColorTranslator]::FromHtml($_.'stop-color') })
    $blend.Positions = [single[]]@($stops | ForEach-Object { [single]::Parse($_.offset, $invariant) })
    $brush.InterpolationColors = $blend
    return $brush
}

function New-BrandFrame([int]$size, [string]$state = 'Normal', [switch]$UseTray) {
    $document = if ($UseTray -or $size -le 32 -or $state -ne 'Normal') { $tray } else { $master }
    $bounds = @($document.svg.viewBox -split '\s+' | ForEach-Object { [single]::Parse($_, $invariant) })
    # Render each icon from vectors at 4x, then downsample once.
    $canvas = [Drawing.Bitmap]::new($size * 4, $size * 4, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [Drawing.Graphics]::FromImage($canvas)
    try {
        $graphics.Clear([Drawing.Color]::Transparent)
        $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.ScaleTransform(($size * 4 / $bounds[2]), ($size * 4 / $bounds[3]))
        $graphics.TranslateTransform(-$bounds[0], -$bounds[1])
        foreach ($shape in $document.svg.ChildNodes) {
            if ($shape.LocalName -notin @('path', 'circle')) { continue }
            $brush = New-BrandBrush $document $shape.fill
            try {
                if ($shape.LocalName -eq 'path') {
                    $path = ConvertTo-BrandPath $shape.d
                    try { $graphics.FillPath($brush, $path) } finally { $path.Dispose() }
                } else {
                    $radius = [single]::Parse($shape.r, $invariant)
                    $graphics.FillEllipse($brush, ([single]$shape.cx - $radius),
                        ([single]$shape.cy - $radius), ($radius * 2), ($radius * 2))
                }
            } finally { $brush.Dispose() }
        }
        $graphics.ResetTransform()
        if ($state -ne 'Normal') {
            $border = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#080D11'))
            $color = if ($state -eq 'Warning') { '#FFB020' } else { '#FF3B5C' }
            $badge = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($color))
            try {
                $s = [single]($size * 4)
                $graphics.FillEllipse($border, ($s * .62), ($s * .62), ($s * .35), ($s * .35))
                $graphics.FillEllipse($badge, ($s * .67), ($s * .67), ($s * .25), ($s * .25))
            } finally { $border.Dispose(); $badge.Dispose() }
        }
        $result = [Drawing.Bitmap]::new($size, $size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $target = [Drawing.Graphics]::FromImage($result)
        try {
            $target.CompositingMode = [Drawing.Drawing2D.CompositingMode]::SourceCopy
            $target.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $target.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $target.DrawImage($canvas, [Drawing.Rectangle]::new(0, 0, $size, $size))
            $stream = [IO.MemoryStream]::new()
            try { $result.Save($stream, [Drawing.Imaging.ImageFormat]::Png); return ,$stream.ToArray() }
            finally { $stream.Dispose() }
        } finally { $target.Dispose(); $result.Dispose() }
    } finally { $graphics.Dispose(); $canvas.Dispose() }
}

function Write-BrandIcon([string]$path, [int[]]$sizes, [byte[][]]$frames) {
    $stream = [IO.File]::Create($path)
    $writer = [IO.BinaryWriter]::new($stream)
    try {
        $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
        $offset = 6 + 16 * $sizes.Count
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            $dimension = if ($sizes[$i] -eq 256) { [byte]0 } else { [byte]$sizes[$i] }
            $writer.Write($dimension); $writer.Write($dimension)
            $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
            $writer.Write([uint32]$frames[$i].Length); $writer.Write([uint32]$offset)
            $offset += $frames[$i].Length
        }
        foreach ($frame in $frames) { $writer.Write($frame) }
    } finally { $writer.Dispose(); $stream.Dispose() }
}

$OutputPath = [IO.Path]::GetFullPath($OutputPath)
$PngPath = [IO.Path]::GetFullPath($PngPath)
$iconDirectory = Split-Path -Parent $OutputPath
$pngDirectory = Split-Path -Parent $PngPath
New-Item -ItemType Directory -Path $iconDirectory, $pngDirectory -Force | Out-Null
$iconName = [IO.Path]::GetFileNameWithoutExtension($OutputPath)
$pngName = [IO.Path]::GetFileNameWithoutExtension($PngPath)
$sizes = [int[]]@(16, 20, 24, 32, 40, 48, 64, 128, 256)
[IO.File]::WriteAllBytes($PngPath, (New-BrandFrame 1024))
[IO.File]::WriteAllBytes((Join-Path $pngDirectory "$pngName-tray.png"), (New-BrandFrame 64 -UseTray))
foreach ($state in @('Normal', 'Warning', 'Critical')) {
    $frames = [Collections.Generic.List[byte[]]]::new()
    foreach ($size in $sizes) { $frames.Add((New-BrandFrame $size $state)) }
    $suffix = if ($state -eq 'Normal') { '' } else { '-' + $state.ToLowerInvariant() }
    Write-BrandIcon (Join-Path $iconDirectory "$iconName$suffix.ico") $sizes $frames.ToArray()
    if ($state -ne 'Normal') {
        [IO.File]::WriteAllBytes((Join-Path $pngDirectory "$pngName$suffix.png"), (New-BrandFrame 64 $state))
    }
}
Write-Output "Exported 01.1 SVG master as PNG and Normal/Warning/Critical ICOs (9 sizes)."

