# Membuat src\LiteWall.ico (16, 24, 32, 48, 64, 256 px; tiap ukuran disimpan sebagai PNG di dalam .ico).
# Cukup dijalankan sekali; hasilnya ikut disimpan di folder src.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot '..\src\LiteWall.ico'

function New-IconPng([int]$s) {
    $bmp = New-Object Drawing.Bitmap $s, $s, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([Drawing.Color]::Transparent)
    $m = [Math]::Max(1, [int]($s * 0.04)); $w = $s - 2 * $m; $r = [int]($s * 0.22)
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc($m, $m, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($m + $w - 2 * $r, $m, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($m + $w - 2 * $r, $m + $w - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($m, $m + $w - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush ([Drawing.Point]::new(0, $m)), ([Drawing.Point]::new(0, $m + $w)), ([Drawing.Color]::FromArgb(255, 0xF4, 0xC1, 0x4E)), ([Drawing.Color]::FromArgb(255, 0xE0, 0x6E, 0x3C))
    $g.FillPath($bg, $path)
    $g.SetClip($path)
    # matahari
    $sun = [Drawing.Color]::FromArgb(255, 0xFF, 0xF6, 0xDC)
    $d = $s * 0.30
    $g.FillEllipse((New-Object Drawing.SolidBrush $sun), [single]($s * 0.56), [single]($s * 0.16), [single]$d, [single]$d)
    # bukit belakang & depan
    $back = New-Object Drawing.Drawing2D.GraphicsPath
    $back.AddBezier([single]0, [single]($s * 0.70), [single]($s * 0.30), [single]($s * 0.48), [single]($s * 0.55), [single]($s * 0.62), [single]$s, [single]($s * 0.52))
    $back.AddLine([single]$s, [single]($s * 0.52), [single]$s, [single]$s); $back.AddLine([single]$s, [single]$s, [single]0, [single]$s); $back.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 0x8E, 0x3B, 0x46))), $back)
    $front = New-Object Drawing.Drawing2D.GraphicsPath
    $front.AddBezier([single]0, [single]($s * 0.84), [single]($s * 0.35), [single]($s * 0.66), [single]($s * 0.70), [single]($s * 0.90), [single]$s, [single]($s * 0.74))
    $front.AddLine([single]$s, [single]($s * 0.74), [single]$s, [single]$s); $front.AddLine([single]$s, [single]$s, [single]0, [single]$s); $front.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 0x3D, 0x2C, 0x5E))), $front)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    if ($s -ge 256) {
        # 256 px: PNG (standar sejak Windows Vista)
        $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    } else {
        # ukuran kecil: DIB 32-bit klasik (paling kompatibel)
        $bw = New-Object IO.BinaryWriter $ms
        $bw.Write([uint32]40); $bw.Write([int32]$s); $bw.Write([int32]($s * 2)); $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]0); $bw.Write([uint32]0); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
        $rect = New-Object Drawing.Rectangle 0, 0, $s, $s
        $bd = $bmp.LockBits($rect, 'ReadOnly', ([Drawing.Imaging.PixelFormat]::Format32bppArgb))
        $px = New-Object byte[] ($bd.Stride * $s)
        [Runtime.InteropServices.Marshal]::Copy($bd.Scan0, $px, 0, $px.Length); $bmp.UnlockBits($bd)
        for ($y = $s - 1; $y -ge 0; $y--) { $bw.Write($px, $y * $bd.Stride, $s * 4) }   # bawah ke atas
        $maskRow = [int]([Math]::Ceiling($s / 32.0) * 4)
        $bw.Write((New-Object byte[] ($maskRow * $s)))                                # AND mask kosong (pakai alpha)
        $bw.Flush()
    }
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 256
$pngs = foreach ($s in $sizes) { , (New-IconPng $s) }
$fs = [IO.File]::Create($out); $bw = New-Object IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()
Write-Host "Ikon dibuat: $out"
