# Recolor source PNGs (black on transparent) to white-on-transparent and emit
# multi-size .ico files used by the tray app. Re-run whenever assets change.
param(
    [string]$AssetsDir = (Join-Path $PSScriptRoot '..\assets')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$AssetsDir = (Resolve-Path $AssetsDir).Path

function Recolor-ToWhite {
    param([string]$SrcPng, [string]$DstPng)
    $src = [System.Drawing.Bitmap]::new($SrcPng)
    $dst = New-Object System.Drawing.Bitmap $src.Width, $src.Height, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    for ($y = 0; $y -lt $src.Height; $y++) {
        for ($x = 0; $x -lt $src.Width; $x++) {
            $p = $src.GetPixel($x, $y)
            $dst.SetPixel($x, $y, [System.Drawing.Color]::FromArgb($p.A, 255, 255, 255))
        }
    }
    $src.Dispose()
    $dst.Save($DstPng, [System.Drawing.Imaging.ImageFormat]::Png)
    $dst.Dispose()
}

function Convert-PngToIco {
    param([string]$PngPath, [string]$IcoPath)
    $sizes = @(16, 24, 32, 48, 64, 128, 256)
    $src = [System.Drawing.Image]::FromFile($PngPath)
    $pngBytes = @()
    foreach ($s in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap $s, $s
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.InterpolationMode = 'HighQualityBicubic'
        $g.SmoothingMode = 'AntiAlias'
        $g.PixelOffsetMode = 'HighQuality'
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.DrawImage($src, (New-Object System.Drawing.Rectangle 0, 0, $s, $s))
        $g.Dispose()
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngBytes += ,($ms.ToArray())
        $ms.Dispose(); $bmp.Dispose()
    }
    $src.Dispose()
    $out = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $out
    $bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
    $offset = 6 + (16 * $sizes.Count)
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $data = $pngBytes[$i]
        $w = if ($s -ge 256) { 0 } else { $s }
        $h = if ($s -ge 256) { 0 } else { $s }
        $bw.Write([Byte]$w); $bw.Write([Byte]$h)
        $bw.Write([Byte]0); $bw.Write([Byte]0)
        $bw.Write([UInt16]1); $bw.Write([UInt16]32)
        $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
        $offset += $data.Length
    }
    foreach ($d in $pngBytes) { $bw.Write($d) }
    [System.IO.File]::WriteAllBytes($IcoPath, $out.ToArray())
    $bw.Dispose(); $out.Dispose()
}

$sources = @{
    'ethernet.ico' = 'image-ethernet.png'
    'wifi.ico'     = 'image.png'
    'switch.ico'   = 'switch.png'
}

foreach ($kv in $sources.GetEnumerator()) {
    $icoPath  = Join-Path $AssetsDir $kv.Key
    $srcPng   = Join-Path $AssetsDir $kv.Value
    $whitePng = Join-Path $AssetsDir ([IO.Path]::GetFileNameWithoutExtension($kv.Value) + '-white.png')
    if (-not (Test-Path $srcPng)) { Write-Host "Skipping $($kv.Key) (no source: $srcPng)"; continue }
    Recolor-ToWhite -SrcPng $srcPng -DstPng $whitePng
    Convert-PngToIco -PngPath $whitePng -IcoPath $icoPath
    Write-Host "Built $icoPath"
}
