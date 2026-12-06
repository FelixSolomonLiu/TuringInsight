param(
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\src\HardwareDashboard.UI\Assets\turing-insight-logo.ico'),
    [string]$PngPath = (Join-Path $PSScriptRoot '..\src\HardwareDashboard.UI\Assets\turing-insight-logo.png'),
    [ValidateSet('Fingerprint', 'Legacy', 'Convergence', 'Trace')]
    [string]$Design = 'Fingerprint'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-Point([float]$x, [float]$y) {
    [System.Drawing.PointF]::new($x, $y)
}

function Add-LogoFanBlade(
    [System.Drawing.Graphics]$graphics,
    [System.Drawing.Brush]$brush,
    [float]$scale,
    [int]$blade
) {
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    switch ($blade) {
        1 {
            $path.StartFigure()
            $path.AddBezier((New-Point 128 101), (New-Point 145 101), (New-Point 155 109), (New-Point 162 121))
            $path.AddBezier((New-Point 162 121), (New-Point 150 128), (New-Point 137 130), (New-Point 124 124))
            $path.AddBezier((New-Point 124 124), (New-Point 115 120), (New-Point 110 113), (New-Point 108 106))
            $path.AddBezier((New-Point 108 106), (New-Point 114 103), (New-Point 120 101), (New-Point 128 101))
        }
        2 {
            $path.StartFigure()
            $path.AddBezier((New-Point 151 142), (New-Point 143 157), (New-Point 132 164), (New-Point 118 166))
            $path.AddBezier((New-Point 118 166), (New-Point 116 152), (New-Point 119 139), (New-Point 130 130))
            $path.AddBezier((New-Point 130 130), (New-Point 138 123), (New-Point 147 121), (New-Point 155 123))
            $path.AddBezier((New-Point 155 123), (New-Point 155 130), (New-Point 154 136), (New-Point 151 142))
        }
        default {
            $path.StartFigure()
            $path.AddBezier((New-Point 105 143), (New-Point 96 129), (New-Point 96 116), (New-Point 102 103))
            $path.AddBezier((New-Point 102 103), (New-Point 116 109), (New-Point 125 119), (New-Point 127 132))
            $path.AddBezier((New-Point 127 132), (New-Point 128 142), (New-Point 125 150), (New-Point 119 156))
            $path.AddBezier((New-Point 119 156), (New-Point 113 153), (New-Point 109 149), (New-Point 105 143))
        }
    }
    $path.CloseFigure()
    $graphics.FillPath($brush, $path)
    $path.Dispose()
}

function New-LogoBrush([string]$hex) {
    return [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml($hex))
}

function New-LogoPen([string]$hex, [float]$width) {
    $pen = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml($hex), $width)
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    return $pen
}

function Draw-ConvergenceLogo([System.Drawing.Graphics]$graphics) {
    $cyan = New-LogoBrush '#44D8F5'
    $dark = New-LogoBrush '#071116'
    $violet = New-LogoBrush '#8098FF'
    $amber = New-LogoBrush '#FFBC57'
    $frame = New-LogoPen '#44D8F5' 13
    $signal = New-LogoPen '#44D8F5' 11
    $edge = New-LogoPen '#44D8F5' 10
    $marker = New-LogoPen '#FFBC57' 8

    $corners = @(
        [System.Drawing.PointF[]]@((New-Point 42 92), (New-Point 42 57), (New-Point 77 57)),
        [System.Drawing.PointF[]]@((New-Point 179 57), (New-Point 214 57), (New-Point 214 92)),
        [System.Drawing.PointF[]]@((New-Point 214 164), (New-Point 214 199), (New-Point 179 199)),
        [System.Drawing.PointF[]]@((New-Point 77 199), (New-Point 42 199), (New-Point 42 164))
    )
    foreach ($corner in $corners) { $graphics.DrawLines($frame, $corner) }

    $signals = @(
        [System.Drawing.PointF[]]@((New-Point 58 100), (New-Point 86 100), (New-Point 114 128)),
        [System.Drawing.PointF[]]@((New-Point 198 100), (New-Point 170 100), (New-Point 142 128)),
        [System.Drawing.PointF[]]@((New-Point 198 156), (New-Point 170 156), (New-Point 142 128)),
        [System.Drawing.PointF[]]@((New-Point 58 156), (New-Point 86 156), (New-Point 114 128))
    )
    foreach ($channel in $signals) { $graphics.DrawLines($signal, $channel) }

    $outer = [System.Drawing.PointF[]]@((New-Point 128 91), (New-Point 165 128), (New-Point 128 165), (New-Point 91 128))
    $inner = [System.Drawing.PointF[]]@((New-Point 128 109), (New-Point 147 128), (New-Point 128 147), (New-Point 109 128))
    $graphics.FillPolygon($dark, $outer)
    $graphics.DrawPolygon($edge, $outer)
    $graphics.FillPolygon($cyan, $inner)
    $graphics.FillEllipse($violet, 80, 94, 12, 12)
    $graphics.FillEllipse($violet, 164, 150, 12, 12)
    $graphics.DrawLine($marker, 188, 68, 206, 68)
    $graphics.FillEllipse($amber, 204, 59, 18, 18)

    $frame.Dispose(); $signal.Dispose(); $edge.Dispose(); $marker.Dispose()
    $cyan.Dispose(); $dark.Dispose(); $violet.Dispose(); $amber.Dispose()
}

function Draw-TraceLogo([System.Drawing.Graphics]$graphics) {
    $cyan = New-LogoBrush '#44D8F5'
    $violet = New-LogoBrush '#8098FF'
    $amber = New-LogoBrush '#FFBC57'
    $frame = New-LogoPen '#153841' 13
    $trace = New-LogoPen '#44D8F5' 13
    $marker = New-LogoPen '#FFBC57' 8

    $corners = @(
        [System.Drawing.PointF[]]@((New-Point 42 82), (New-Point 42 55), (New-Point 102 55)),
        [System.Drawing.PointF[]]@((New-Point 154 55), (New-Point 214 55), (New-Point 214 117)),
        [System.Drawing.PointF[]]@((New-Point 214 174), (New-Point 214 201), (New-Point 154 201)),
        [System.Drawing.PointF[]]@((New-Point 102 201), (New-Point 42 201), (New-Point 42 139))
    )
    foreach ($corner in $corners) { $graphics.DrawLines($frame, $corner) }
    $points = [System.Drawing.PointF[]]@(
        (New-Point 35 128), (New-Point 79 128), (New-Point 97 104), (New-Point 121 140),
        (New-Point 146 86), (New-Point 168 128), (New-Point 221 128))
    $graphics.DrawLines($trace, $points)
    $graphics.DrawLine($trace, 128, 137, 128, 176)
    $diamond = [System.Drawing.PointF[]]@((New-Point 128 177), (New-Point 148 197), (New-Point 128 217), (New-Point 108 197))
    $graphics.FillPolygon($cyan, $diamond)
    $graphics.FillEllipse($violet, 72, 121, 14, 14)
    $graphics.FillEllipse($violet, 161, 121, 14, 14)
    $graphics.DrawLine($marker, 190, 112, 205, 112)
    $graphics.FillEllipse($amber, 207, 103, 18, 18)

    $frame.Dispose(); $trace.Dispose(); $marker.Dispose()
    $cyan.Dispose(); $violet.Dispose(); $amber.Dispose()
}

function New-LogoPng([int]$size) {
    $bitmap = [System.Drawing.Bitmap]::new(
        $size,
        $size,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $graphics.Clear([System.Drawing.Color]::Transparent)
    $scale = $size / 256.0
    $graphics.ScaleTransform($scale, $scale)

    if ($Design -eq 'Convergence') {
        Draw-ConvergenceLogo $graphics
    }
    elseif ($Design -eq 'Trace') {
        Draw-TraceLogo $graphics
    }
    else {
    $cyan = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#50DDF8'))
    $dark = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#071116'))
    $violet = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#8098FF'))
    $outerPen = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#50DDF8'), 10)
    $outerPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $innerPen = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#153841'), 5)
    $innerPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $violetPen = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#8098FF'), 6)
    $violetPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $violetPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

    $outer = [System.Drawing.PointF[]]@(
        (New-Point 128 12), (New-Point 232 72), (New-Point 232 184),
        (New-Point 128 244), (New-Point 24 184), (New-Point 24 72))
    $inner = [System.Drawing.PointF[]]@(
        (New-Point 128 40), (New-Point 207 86), (New-Point 207 170),
        (New-Point 128 216), (New-Point 49 170), (New-Point 49 86))
    $graphics.DrawPolygon($outerPen, $outer)
    $graphics.DrawPolygon($innerPen, $inner)
    $graphics.FillEllipse($cyan, 101, 101, 54, 54)
    Add-LogoFanBlade $graphics $dark $scale 1
    Add-LogoFanBlade $graphics $dark $scale 2
    Add-LogoFanBlade $graphics $dark $scale 3
    $graphics.FillEllipse($violet, 120, 120, 16, 16)
    $graphics.DrawLine($violetPen, 128, 69, 128, 87)
    $graphics.DrawLine($violetPen, 128, 169, 128, 187)
    $graphics.DrawLine($violetPen, 69, 128, 87, 128)
    $graphics.DrawLine($violetPen, 169, 128, 187, 128)

    $violetPen.Dispose(); $innerPen.Dispose(); $outerPen.Dispose()
    $violet.Dispose(); $dark.Dispose(); $cyan.Dispose()
    }

    $stream = [System.IO.MemoryStream]::new()
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $png = $stream.ToArray()
    $stream.Dispose()
    $graphics.Dispose(); $bitmap.Dispose()
    return $png
}

function ConvertTo-Ico([byte[][]]$images, [int[]]$sizes, [string]$path) {
    $directorySize = 6 + (16 * $images.Count)
    $offset = $directorySize
    $stream = [System.IO.FileStream]::new($path, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    $writer = [System.IO.BinaryWriter]::new($stream)
    $writer.Write([UInt16]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]$images.Count)
    for ($i = 0; $i -lt $images.Count; $i++) {
        $dimension = if ($sizes[$i] -eq 256) { [byte]0 } else { [byte]$sizes[$i] }
        $writer.Write($dimension)
        $writer.Write($dimension)
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([UInt16]1)
        $writer.Write([UInt16]32)
        $writer.Write([UInt32]$images[$i].Length)
        $writer.Write([UInt32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write($image) }
    $writer.Flush(); $writer.Dispose(); $stream.Dispose()
}

function New-FingerprintPng([int]$size, [string]$state) {
    $assets = Join-Path $PSScriptRoot '..\src\HardwareDashboard.UI\Assets'
    $sourceName = if ($size -le 32 -or $state -ne 'Normal') {
        'turing-insight-logo-tray.png'
    } else {
        'turing-insight-logo.png'
    }
    $source = [System.Drawing.Image]::FromFile((Join-Path $assets $sourceName))
    try {
        $bitmap = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        try {
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.Clear([System.Drawing.Color]::Transparent)
                $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
                $graphics.DrawImage($source, [System.Drawing.Rectangle]::new(0, 0, $size, $size))

                if ($state -ne 'Normal') {
                    $badge = New-LogoBrush $(if ($state -eq 'Warning') { '#FFB020' } else { '#FF3B5C' })
                    $border = New-LogoBrush '#080D11'
                    try {
                        $diameter = [float]($size * 0.35)
                        $position = [float]($size * 0.62)
                        $inset = [float]($size * 0.05)
                        $graphics.FillEllipse($border, $position, $position, $diameter, $diameter)
                        $graphics.FillEllipse($badge, ($position + $inset), ($position + $inset),
                            ($diameter - 2 * $inset), ($diameter - 2 * $inset))
                    }
                    finally {
                        $badge.Dispose()
                        $border.Dispose()
                    }
                }
            }
            finally {
                $graphics.Dispose()
            }

            $stream = [System.IO.MemoryStream]::new()
            try {
                $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
                return ,$stream.ToArray()
            }
            finally {
                $stream.Dispose()
            }
        }
        finally {
            $bitmap.Dispose()
        }
    }
    finally {
        $source.Dispose()
    }
}

$resolved = [System.IO.Path]::GetFullPath($OutputPath)
$directory = [System.IO.Path]::GetDirectoryName($resolved)
if (-not (Test-Path $directory)) { New-Item -ItemType Directory -Path $directory -Force | Out-Null }
$sizes = [int[]]@(16, 24, 32, 48, 64, 128, 256)
$pngResolved = [System.IO.Path]::GetFullPath($PngPath)
$pngDirectory = [System.IO.Path]::GetDirectoryName($pngResolved)
if (-not (Test-Path $pngDirectory)) { New-Item -ItemType Directory -Path $pngDirectory -Force | Out-Null }

if ($Design -eq 'Fingerprint') {
    # The checked-in PNGs are exports of the approved full-size and small-size SVGs.
    $sourcePng = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\src\HardwareDashboard.UI\Assets\turing-insight-logo.png'))
    if ($sourcePng -ne $pngResolved) {
        [System.IO.File]::Copy($sourcePng, $pngResolved, $true)
    }
    $iconName = [System.IO.Path]::GetFileNameWithoutExtension($resolved)
    $imageName = [System.IO.Path]::GetFileNameWithoutExtension($pngResolved)
    $trayPngIndex = [Array]::IndexOf($sizes, 64)
    foreach ($state in @('Normal', 'Warning', 'Critical')) {
        $frames = [System.Collections.Generic.List[byte[]]]::new()
        foreach ($size in $sizes) {
            $frames.Add((New-FingerprintPng $size $state))
        }

        if ($state -eq 'Normal') {
            $iconPath = $resolved
        } else {
            $suffix = $state.ToLowerInvariant()
            $iconPath = Join-Path $directory "$iconName-$suffix.ico"
            $statusPng = Join-Path $pngDirectory "$imageName-$suffix.png"
            [System.IO.File]::WriteAllBytes($statusPng, $frames[$trayPngIndex])
            Write-Output "Generated $statusPng"
        }
        ConvertTo-Ico ($frames.ToArray()) $sizes $iconPath
        Write-Output "Generated $iconPath"
    }
    return
}

$imageList = [System.Collections.Generic.List[byte[]]]::new()
foreach ($size in $sizes) { [void]$imageList.Add((New-LogoPng $size)) }
$images = $imageList.ToArray()
ConvertTo-Ico $images $sizes $resolved
[System.IO.File]::WriteAllBytes($pngResolved, $images[$images.Count - 1])
Write-Output "Generated $resolved ($((Get-Item $resolved).Length) bytes)"
Write-Output "Generated $pngResolved ($((Get-Item $pngResolved).Length) bytes)"
