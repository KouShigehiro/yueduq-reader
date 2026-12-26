using PDFtoImage;
using SkiaSharp;
using YueDuq.Core.Abstractions;
using YueDuq.Core.Models;

namespace YueDuq.Formats.Pdf;

/// <summary>PDF 文档：基于 PDFtoImage（PDFium）逐页渲染为位图。</summary>
public sealed class PdfBook : IFixedLayoutBook
{
    private readonly string _filePath;

    private PdfBook(string filePath, Book metadata, int pageCount)
    {
        _filePath = filePath;
        Metadata = metadata;
        PageCount = pageCount;
    }

    public Book Metadata { get; }

    public BookFormat Format => BookFormat.Pdf;

    public int PageCount { get; }

    public static Task<PdfBook> OpenAsync(string filePath, CancellationToken ct = default)
        => Task.Run(() => Open(filePath), ct);

    private static PdfBook Open(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("找不到 PDF 文件。", filePath);
        }

        int pageCount;
        using (var stream = File.OpenRead(filePath))
        {
            pageCount = Conversion.GetPageCount(stream, leaveOpen: false, password: null);
        }

        if (pageCount <= 0)
        {
            throw new InvalidDataException($"PDF 没有可渲染页面：{filePath}");
        }

        var metadata = new Book
        {
            Title = Path.GetFileNameWithoutExtension(filePath),
            FilePath = filePath,
            Format = BookFormat.Pdf,
            FileSize = new FileInfo(filePath).Length,
            TotalPages = pageCount,
        };

        return new PdfBook(filePath, metadata, pageCount);
    }

    public Task<byte[]?> GetCoverAsync(CancellationToken ct = default)
        => Task.FromResult<byte[]?>(null);

    public Task<PageSize?> GetPageSizeAsync(int pageIndex, CancellationToken ct = default)
        => Task.Run<PageSize?>(() =>
        {
            ValidatePage(pageIndex);
            using var stream = File.OpenRead(_filePath);
            var size = Conversion.GetPageSize(stream, pageIndex, leaveOpen: false, password: null);
            return new PageSize((int)Math.Round(size.Width), (int)Math.Round(size.Height));
        }, ct);

    public Task<byte[]> RenderPageAsync(int pageIndex, PageRenderOptions options, CancellationToken ct = default)
        => Task.Run(() =>
        {
            ValidatePage(pageIndex);

            // 取页面物理尺寸（pt）换算渲染 DPI，使输出位图恰好落在限制内
            double pageWidth, pageHeight;
            using (var probe = File.OpenRead(_filePath))
            {
                var size = Conversion.GetPageSize(probe, pageIndex, leaveOpen: false, password: null);
                pageWidth = Math.Max(1, size.Width);
                pageHeight = Math.Max(1, size.Height);
            }

            double scale = Math.Min(options.MaxWidthPx / pageWidth, options.MaxHeightPx / pageHeight);
            int dpi = Math.Clamp((int)Math.Round(72 * scale), 24, 1200);

            var renderOptions = new RenderOptions
            {
                Dpi = dpi,
                WithAnnotations = true,
            };

            using var stream = File.OpenRead(_filePath);
            using var bitmap = Conversion.ToImage(stream, pageIndex, leaveOpen: false, password: null, renderOptions);

            return Rendering.ImageRendering.EncodeJpeg(bitmap, options.JpegQuality)
                ?? throw new InvalidOperationException("PDF 页面编码失败。");
        }, ct);

    private void ValidatePage(int pageIndex)
    {
        if (pageIndex < 0 || pageIndex >= PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), $"页码越界：{pageIndex}（共 {PageCount} 页）");
        }
    }

    public void Dispose()
    {
        // 每次渲染使用短生命周期文件流，无需释放资源
    }
}
