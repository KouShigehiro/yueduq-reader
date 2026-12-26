using System.IO.Compression;
using System.Text;

namespace YueDuq.Tests;

/// <summary>测试用样本文件生成器：最小 PDF / EPUB / CBZ（BMP 页）。</summary>
public static class SampleFiles
{
    /// <summary>生成单页最小 PDF（含正确 xref 偏移）。</summary>
    public static void WriteMinimalPdf(string path)
    {
        var content = "BT /F1 36 Tf 72 700 Td (YueDuq Test) Tj ET";
        var objects = new[]
        {
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n",
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>\nendobj\n",
            $"4 0 obj\n<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}\nendstream\nendobj\n",
            "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n",
        };

        var sb = new StringBuilder();
        sb.Append("%PDF-1.4\n");

        var offsets = new List<int>();
        foreach (var obj in objects)
        {
            offsets.Add(sb.Length);
            sb.Append(obj);
        }

        int xrefPosition = sb.Length;
        sb.Append("xref\n0 6\n");
        sb.Append("0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            sb.Append($"{offset:D10} 00000 n \n");
        }
        sb.Append($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xrefPosition}\n%%EOF\n");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
    }

    /// <summary>生成纯色 24 位 BMP。</summary>
    public static void WriteSolidBmp(string path, int width, int height, byte r, byte g, byte b)
    {
        int rowSize = (width * 3 + 3) / 4 * 4;
        int pixelBytes = rowSize * height;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        using var writer = new BinaryWriter(file);

        // BITMAPFILEHEADER
        writer.Write((byte)'B');
        writer.Write((byte)'M');
        writer.Write(54 + pixelBytes);
        writer.Write(0);
        writer.Write(54);

        // BITMAPINFOHEADER
        writer.Write(40);
        writer.Write(width);
        writer.Write(height);
        writer.Write((short)1);
        writer.Write((short)24);
        writer.Write(0);
        writer.Write(pixelBytes);
        writer.Write(2835);
        writer.Write(2835);
        writer.Write(0);
        writer.Write(0);

        var row = new byte[rowSize];
        for (int x = 0; x < width; x++)
        {
            row[x * 3] = b;
            row[x * 3 + 1] = g;
            row[x * 3 + 2] = r;
        }

        for (int y = 0; y < height; y++)
        {
            writer.Write(row, 0, rowSize);
        }
    }

    /// <summary>生成 N 页迷你漫画 CBZ（BMP 页）。</summary>
    public static void WriteMiniCbz(string path, int pageCount = 3)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Delete(path);

        var pageDir = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "_pages");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            for (int i = 1; i <= pageCount; i++)
            {
                var pagePath = Path.Combine(pageDir, $"page{i:D3}.bmp");
                WriteSolidBmp(pagePath, 300, 450, (byte)(40 * i), (byte)(80 + 30 * i), (byte)(160));

                var entry = zip.CreateEntry($"page{i:D3}.bmp", CompressionLevel.NoCompression);
                using var entryStream = entry.Open();
                using var source = File.OpenRead(pagePath);
                source.CopyTo(entryStream);
            }
        }
    }

    /// <summary>生成两章迷你 EPUB 3（可用导航）。</summary>
    public static void WriteMiniEpub(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Delete(path);

        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        // mimetype 必须是首个条目且不压缩
        var mimeEntry = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
        using (var stream = mimeEntry.Open())
        {
            var bytes = Encoding.ASCII.GetBytes("application/epub+zip");
            stream.Write(bytes, 0, bytes.Length);
        }

        AddText(zip, "META-INF/container.xml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles>
                <rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/>
              </rootfiles>
            </container>
            """);

        AddText(zip, "OEBPS/content.opf", """
            <?xml version="1.0" encoding="UTF-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="uid">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="uid">urn:uuid:yueduq-sample</dc:identifier>
                <dc:title>YueDuq 测试书</dc:title>
                <dc:creator>测试作者</dc:creator>
                <dc:language>zh-CN</dc:language>
              </metadata>
              <manifest>
                <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
                <item id="ch1" href="chapter1.xhtml" media-type="application/xhtml+xml"/>
                <item id="ch2" href="chapter2.xhtml" media-type="application/xhtml+xml"/>
              </manifest>
              <spine>
                <itemref idref="ch1"/>
                <itemref idref="ch2"/>
              </spine>
            </package>
            """);

        AddText(zip, "OEBPS/nav.xhtml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
              <head><title>目录</title></head>
              <body>
                <nav epub:type="toc">
                  <ol>
                    <li><a href="chapter1.xhtml">第一章 开始</a></li>
                    <li><a href="chapter2.xhtml">第二章 继续</a></li>
                  </ol>
                </nav>
              </body>
            </html>
            """);

        AddText(zip, "OEBPS/chapter1.xhtml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml">
              <head><title>第一章</title></head>
              <body><h1>第一章 开始</h1><p>这是第一章的测试正文。</p></body>
            </html>
            """);

        AddText(zip, "OEBPS/chapter2.xhtml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml">
              <head><title>第二章</title></head>
              <body><h1>第二章 继续</h1><p>这是第二章的测试正文。</p></body>
            </html>
            """);
    }

    private static void AddText(ZipArchive zip, string entryName, string text)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
