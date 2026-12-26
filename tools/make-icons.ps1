# 把 Logo 目录下的多尺寸 ICO 合并为应用图标并导出 PNG（供 MSIX 使用）
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path $PSScriptRoot -Parent
$logoDir = Join-Path $repoRoot "Logo"
$assetsDir = Join-Path $repoRoot "src\YueDuq.App\Assets"
New-Item -ItemType Directory -Force -Path $assetsDir | Out-Null

$sources = @(
    (Join-Path $logoDir "Books 16.ico"),
    (Join-Path $logoDir "Books 32.ico"),
    (Join-Path $logoDir "Books 48.ico"),
    (Join-Path $logoDir "Books 256.ico")
)

foreach ($s in $sources) {
    if (-not (Test-Path $s)) { throw "缺少图标文件: $s" }
}

# 解析每个 ICO 的图像条目
$entries = @()
foreach ($file in $sources) {
    $bytes = [IO.File]::ReadAllBytes($file)
    $count = [BitConverter]::ToUInt16($bytes, 4)
    for ($i = 0; $i -lt $count; $i++) {
        $off = 6 + 16 * $i
        $w = [int]$bytes[$off]
        $h = [int]$bytes[$off + 1]
        $planes = [BitConverter]::ToUInt16($bytes, $off + 4)
        $bpp = [BitConverter]::ToUInt16($bytes, $off + 6)
        $len = [BitConverter]::ToUInt32($bytes, $off + 8)
        $pos = [BitConverter]::ToUInt32($bytes, $off + 12)
        $data = New-Object byte[] $len
        [Array]::Copy($bytes, $pos, $data, 0, $len)
        $entries += [PSCustomObject]@{
            Width = $w; Height = $h; Planes = $planes; Bpp = $bpp; Data = $data
        }
    }
}

# 按尺寸从小到大排列（宽度字节 0 表示 256）
$entries = $entries | Sort-Object { if ($_.Width -eq 0) { 256 } else { $_.Width } }

# 重写为单个多尺寸 ICO
$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($out)
$bw.Write([UInt16]0)               # 保留
$bw.Write([UInt16]1)               # 类型：图标
$bw.Write([UInt16]$entries.Count)  # 条目数

$dataOffset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
    $bw.Write([byte]$e.Width)
    $bw.Write([byte]$e.Height)
    $bw.Write([byte]0)             # 调色板数
    $bw.Write([byte]0)             # 保留
    $bw.Write([UInt16]$e.Planes)
    $bw.Write([UInt16]$e.Bpp)
    $bw.Write([UInt32]$e.Data.Length)
    $bw.Write([UInt32]$dataOffset)
    $dataOffset += $e.Data.Length
}
foreach ($e in $entries) {
    $bw.Write($e.Data)
}
$bw.Flush()

$icoPath = Join-Path $assetsDir "Books.ico"
[IO.File]::WriteAllBytes($icoPath, $out.ToArray())
$bw.Dispose()
$out.Dispose()

# 导出 256x256 PNG（MSIX 磁贴等后续用途的源图）
$png256 = $entries | Where-Object { $_.Width -eq 0 } | Select-Object -First 1
if ($null -ne $png256) {
    [IO.File]::WriteAllBytes((Join-Path $assetsDir "Books.png"), $png256.Data)
}

Write-Host "生成完成 ($($entries.Count) 个尺寸):"
Get-ChildItem $assetsDir | ForEach-Object { " - $($_.Name) ($($_.Length) B)" }
