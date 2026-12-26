using YueDuq.Core.Models;
using YueDuq.Core.Reading;

namespace YueDuq.Core.Abstractions;

/// <summary>渲染页面的参数。</summary>
public sealed record PageRenderOptions(int MaxWidthPx, int MaxHeightPx, int JpegQuality = 85)
{
    /// <summary>按最长边限制尺寸。</summary>
    public static PageRenderOptions Fit(int maxEdge, int jpegQuality = 85) =>
        new(maxEdge, maxEdge, jpegQuality);
}

public readonly record struct PageSize(int Width, int Height);

/// <summary>统一文档模型：所有格式解析结果的共同门面。</summary>
public interface IBookDocument : IDisposable
{
    /// <summary>解析出的元数据（Id 等数据库字段由调用方填充）。</summary>
    Book Metadata { get; }

    BookFormat Format { get; }

    /// <summary>封面原始图片字节（可能为 null）。</summary>
    Task<byte[]?> GetCoverAsync(CancellationToken ct = default);
}

/// <summary>重排版式文档（EPUB / MOBI）。</summary>
public interface IReflowableBook : IBookDocument
{
    IReadOnlyList<BookChapter> Chapters { get; }

    /// <summary>获取章节 HTML（已做基本清理，仍为 XHTML/HTML 片段）。</summary>
    Task<string> GetChapterHtmlAsync(int chapterIndex, CancellationToken ct = default);

    /// <summary>获取章节内引用的资源（图片 / CSS）。href 为相对当前章节路径的相对地址。</summary>
    Task<BookResource?> GetResourceAsync(int chapterIndex, string href, CancellationToken ct = default);
}

public sealed record BookResource(string MimeType, byte[] Content);

/// <summary>固定版式文档（PDF / 漫画归档）。</summary>
public interface IFixedLayoutBook : IBookDocument
{
    int PageCount { get; }

    /// <summary>把指定页渲染为编码后的图片字节（JPEG，除非 options 另行指定）。</summary>
    Task<byte[]> RenderPageAsync(int pageIndex, PageRenderOptions options, CancellationToken ct = default);

    Task<PageSize?> GetPageSizeAsync(int pageIndex, CancellationToken ct = default);
}

/// <summary>格式解析器：按文件打开对应文档。</summary>
public interface IBookParser
{
    bool CanParse(BookFormat format);

    Task<IBookDocument> OpenAsync(string filePath, BookFormat format, CancellationToken ct = default);
}

/// <summary>扫描进度汇报。</summary>
public sealed record ScanProgress(int Discovered, int Imported, int Skipped, string? CurrentFile)
{
    public static ScanProgress Empty => new(0, 0, 0, null);
}

/// <summary>阅读位置解析出的阅读目标信息。</summary>
public sealed record ReadingOutline(
    bool IsReflowable,
    IReadOnlyList<BookChapter> Chapters,
    int PageCount);
