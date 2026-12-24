# 由 PNG 源图生成多尺寸 .ico（含 BMP 与 PNG 混合条目），供项目 ApplicationIcon 使用。
param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Target
)

Add-Type -AssemblyName System.Drawing

$sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
$src = [System.Drawing.Image]::FromFile($Source)

# 源图按正方形裁切并缩放到 1024 作为母版
$edge = [Math]::Min($src.Width, $src.Height)
$master = New-Object System.Drawing.Bitmap 1024, 1024
$g = [System.Drawing.Graphics]::FromImage($master)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
$g.DrawImage($src, (New-Object System.Drawing.Rectangle 0, 0, 1024, 1024),
    (New-Object System.Drawing.Rectangle ([int](($src.Width - $edge) / 2)), ([int](($src.Height - $edge) / 2)), $edge, $edge),
    [System.Drawing.GraphicsUnit]::Pixel)
$g.Dispose()

$entries = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $gg = [System.Drawing.Graphics]::FromImage($bmp)
    $gg.Clear([System.Drawing.Color]::Transparent)
    $gg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $gg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $gg.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $gg.DrawImage($master, (New-Object System.Drawing.Rectangle 0, 0, $s, $s))
    $gg.Dispose()

    if ($s -ge 256) {
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $entries += [pscustomobject]@{ Size = $s; Data = $ms.ToArray(); IsPng = $true }
        $ms.Dispose()
    }
    else {
        $ms = New-Object System.IO.MemoryStream
        $bw = New-Object System.IO.BinaryWriter $ms
        # BITMAPINFOHEADER
        $bw.Write([int]40); $bw.Write([int]$s); $bw.Write([int]($s * 2))
        $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]0)
        $bw.Write([int]($s * $s * 4)); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
        # XOR 位图（BGRA，自下而上）
        $rect = New-Object System.Drawing.Rectangle 0, 0, $s, $s
        $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $buf = New-Object byte[] ($s * $s * 4)
        [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $buf, 0, $buf.Length)
        $bmp.UnlockBits($data)
        for ($y = $s - 1; $y -ge 0; $y--) { $bw.Write($buf, $y * $s * 4, $s * 4) }
        # AND 掩码
        $maskStride = [int]([Math]::Ceiling($s / 32.0) * 4)
        $bw.Write((New-Object byte[] ($maskStride * $s)))
        $bw.Flush()
        $entries += [pscustomobject]@{ Size = $s; Data = $ms.ToArray(); IsPng = $false }
        $bw.Dispose(); $ms.Dispose()
    }
    $bmp.Dispose()
}
$master.Dispose(); $src.Dispose()

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
    $dim = if ($e.Size -ge 256) { 0 } else { $e.Size }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]$e.Data.Length); $w.Write([int]$offset)
    $offset += $e.Data.Length
}
foreach ($e in $entries) { $w.Write($e.Data, 0, $e.Data.Length) }
$w.Flush()

[System.IO.File]::WriteAllBytes($Target, $out.ToArray())
$w.Dispose(); $out.Dispose()
Write-Output ("ICO written: {0} ({1} bytes, {2} entries)" -f $Target, (Get-Item $Target).Length, $entries.Count)
