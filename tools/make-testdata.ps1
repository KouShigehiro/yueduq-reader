# 生成 YueDuq 测试用样本文件（PDF / EPUB / CBZ），输出到仓库 testdata 目录
$ErrorActionPreference = "Stop"
$root = Join-Path $PSScriptRoot "..\testdata"
New-Item -ItemType Directory -Force -Path $root | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $root "comics") | Out-Null

$ascii = [System.Text.Encoding]::ASCII

# ---------- 1) 最小单页 PDF ----------
function Write-MinimalPdf([string]$path, [string]$label) {
    $content = "BT /F1 36 Tf 72 700 Td ($label) Tj ET"
    $objs = @()
    $objs += "1 0 obj`n<< /Type /Catalog /Pages 2 0 R >>`nendobj`n"
    $objs += "2 0 obj`n<< /Type /Pages /Kids [3 0 R] /Count 1 >>`nendobj`n"
    $objs += "3 0 obj`n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>`nendobj`n"
    $objs += "4 0 obj`n<< /Length $($content.Length) >>`nstream`n$content`nendstream`nendobj`n"
    $objs += "5 0 obj`n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>`nendobj`n"

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append("%PDF-1.4`n")
    $offsets = @()
    foreach ($o in $objs) { $offsets += $sb.Length; [void]$sb.Append($o) }
    $xrefPos = $sb.Length
    [void]$sb.Append("xref`n0 6`n0000000000 65535 f `n")
    foreach ($off in $offsets) { [void]$sb.Append(("{0:D10} 00000 n `n" -f $off)) }
    [void]$sb.Append("trailer`n<< /Size 6 /Root 1 0 R >>`nstartxref`n$xrefPos`n%%EOF`n")
    [System.IO.File]::WriteAllText($path, $sb.ToString(), $ascii)
}

Write-MinimalPdf (Join-Path $root "sample-book.pdf") "Books Sample PDF"

# ---------- 2) 纯色 BMP ----------
function Write-SolidBmp([string]$path, [int]$w, [int]$h, [int]$r, [int]$g, [int]$b) {
    $rowSize = [Math]::Ceiling($w * 3 / 4) * 4
    $pixelBytes = $rowSize * $h
    $fs = [System.IO.File]::Create($path)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        $bw.Write([byte][char]'B'); $bw.Write([byte][char]'M')
        $bw.Write([int](54 + $pixelBytes)); $bw.Write([int]0); $bw.Write([int]54)
        $bw.Write([int]40); $bw.Write([int]$w); $bw.Write([int]$h)
        $bw.Write([int16]1); $bw.Write([int16]24); $bw.Write([int]0); $bw.Write([int]$pixelBytes)
        $bw.Write([int]2835); $bw.Write([int]2835); $bw.Write([int]0); $bw.Write([int]0)
        $row = New-Object byte[] $rowSize
        for ($x = 0; $x -lt $w; $x++) { $row[$x * 3] = [byte]$b; $row[$x * 3 + 1] = [byte]$g; $row[$x * 3 + 2] = [byte]$r }
        for ($y = 0; $y -lt $h; $y++) { $bw.Write($row, 0, $rowSize) }
    } finally { $bw.Dispose(); $fs.Dispose() }
}

# ---------- 3) 迷你漫画 CBZ（5 页 BMP） ----------
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$cbzPath = Join-Path $root "comics\sample-comic.cbz"
if (Test-Path $cbzPath) { Remove-Item $cbzPath -Force }
$pageDir = Join-Path $env:TEMP "yueduq-pages"
New-Item -ItemType Directory -Force -Path $pageDir | Out-Null

$zip = [System.IO.Compression.ZipFile]::Open($cbzPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    for ($i = 1; $i -le 5; $i++) {
        $pagePath = Join-Path $pageDir ("page{0:D3}.bmp" -f $i)
        Write-SolidBmp $pagePath 400 600 (30 * $i) (60 + 25 * $i) (140 + 15 * $i)
        $entry = $zip.CreateEntry(("page{0:D3}.bmp" -f $i), [System.IO.Compression.CompressionLevel]::NoCompression)
        $es = $entry.Open()
        try {
            $bytes = [System.IO.File]::ReadAllBytes($pagePath)
            $es.Write($bytes, 0, $bytes.Length)
        } finally { $es.Dispose() }
    }
} finally { $zip.Dispose() }

# ---------- 4) 迷你 EPUB 3（2 章） ----------
$epubPath = Join-Path $root "sample-epub.epub"
if (Test-Path $epubPath) { Remove-Item $epubPath -Force }

$utf8 = New-Object System.Text.UTF8Encoding($false)
$zip = [System.IO.Compression.ZipFile]::Open($epubPath, [System.IO.Compression.ZipArchiveMode]::Create)
function Add-ZipText($zip, [string]$name, [string]$text, $encoding, $level) {
    $entry = $zip.CreateEntry($name, $level)
    $s = $entry.Open()
    try { $bytes = $encoding.GetBytes($text); $s.Write($bytes, 0, $bytes.Length) } finally { $s.Dispose() }
}
try {
    Add-ZipText $zip "mimetype" "application/epub+zip" $ascii ([System.IO.Compression.CompressionLevel]::NoCompression)
    Add-ZipText $zip "META-INF/container.xml" '<?xml version="1.0" encoding="UTF-8"?>
<container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
  <rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles>
</container>' $utf8 ([System.IO.Compression.CompressionLevel]::Optimal)
    Add-ZipText $zip "OEBPS/content.opf" '<?xml version="1.0" encoding="UTF-8"?>
<package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="uid">
  <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
    <dc:identifier id="uid">urn:uuid:yueduq-sample-epub</dc:identifier>
    <dc:title>Books 示例书</dc:title>
    <dc:creator>KouShigehiro</dc:creator>
    <dc:language>zh-CN</dc:language>
  </metadata>
  <manifest>
    <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
    <item id="ch1" href="chapter1.xhtml" media-type="application/xhtml+xml"/>
    <item id="ch2" href="chapter2.xhtml" media-type="application/xhtml+xml"/>
  </manifest>
  <spine><itemref idref="ch1"/><itemref idref="ch2"/></spine>
</package>' $utf8 ([System.IO.Compression.CompressionLevel]::Optimal)
    Add-ZipText $zip "OEBPS/nav.xhtml" '<?xml version="1.0" encoding="UTF-8"?>
<html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
<head><title>目录</title></head>
<body><nav epub:type="toc"><ol>
<li><a href="chapter1.xhtml">第一章 你好，Books</a></li>
<li><a href="chapter2.xhtml">第二章 阅读的艺术</a></li>
</ol></nav></body></html>' $utf8 ([System.IO.Compression.CompressionLevel]::Optimal)
    Add-ZipText $zip "OEBPS/chapter1.xhtml" '<?xml version="1.0" encoding="UTF-8"?>
<html xmlns="http://www.w3.org/1999/xhtml">
<head><title>第一章</title></head>
<body><h1>第一章 你好，Books</h1><p>这是 Books 示例书的第一章正文，用于验证 EPUB 解析、章节列表与阅读器渲染。</p></body></html>' $utf8 ([System.IO.Compression.CompressionLevel]::Optimal)
    Add-ZipText $zip "OEBPS/chapter2.xhtml" '<?xml version="1.0" encoding="UTF-8"?>
<html xmlns="http://www.w3.org/1999/xhtml">
<head><title>第二章</title></head>
<body><h1>第二章 阅读的艺术</h1><p>第二章正文。后续里程碑将支持字体、行距与批注等阅读设置。</p></body></html>' $utf8 ([System.IO.Compression.CompressionLevel]::Optimal)
} finally { $zip.Dispose() }

Write-Host "已生成测试数据到: $root"
Get-ChildItem -Recurse $root -File | ForEach-Object { " - " + $_.FullName }
