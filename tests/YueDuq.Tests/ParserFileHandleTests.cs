using System.IO.Compression;
using System.Text;
using YueDuq.Core.Models;
using YueDuq.Formats;
using Xunit;

namespace YueDuq.Tests;

/// <summary>解析器文件句柄释放契约：无论成功或失败都不应阻止调用方删除源文件。</summary>
public sealed class ParserFileHandleTests
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "yueduq-handle-tests", Guid.NewGuid().ToString("N"));

    private readonly BookParserService _parser = new();

    [Fact]
    public async Task SuccessfulParse_ReleasesFileHandle_Epub()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "ok.epub");
        SampleFiles.WriteMiniEpub(path);

        using (var document = await _parser.OpenAsync(path, BookFormat.Epub))
        {
            Assert.Equal(BookFormat.Epub, document.Format);
        }

        File.Delete(path);
    }

    [Fact]
    public async Task FailedParse_ReleasesFileHandle_CorruptEpub()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "corrupt.epub");
        WriteCorruptEpub(path);

        await Assert.ThrowsAnyAsync<Exception>(
            () => _parser.OpenAsync(path, BookFormat.Epub));

        File.Delete(path);
    }

    [Fact]
    public async Task SuccessfulParse_ReleasesFileHandle_Pdf()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "ok.pdf");
        SampleFiles.WriteMinimalPdf(path);

        using (var document = await _parser.OpenAsync(path, BookFormat.Pdf))
        {
            Assert.Equal(BookFormat.Pdf, document.Format);
        }

        File.Delete(path);
    }

    /// <summary>结构完整但 package XML 非法的 EPUB：解析必然失败。</summary>
    private static void WriteCorruptEpub(string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        var mimeEntry = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
        using (var s = mimeEntry.Open())
        {
            var b = Encoding.ASCII.GetBytes("application/epub+zip");
            s.Write(b, 0, b.Length);
        }

        AddText(zip, "META-INF/container.xml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles>
                <rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/>
              </rootfiles>
            </container>
            """);

        // 故意写入非良构 XML
        AddText(zip, "OEBPS/content.opf", "<package><metadata><dc:title>Broken</metadata></package>");
    }

    private static void AddText(ZipArchive zip, string entryName, string text)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
