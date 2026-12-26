namespace YueDuq.Core.Models;

/// <summary>书库中的一本书（电子书或漫画）。</summary>
public class Book
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public string? Author { get; set; }

    public string? Publisher { get; set; }

    public string? Language { get; set; }

    public string? Description { get; set; }

    public string? Series { get; set; }

    public string? Volume { get; set; }

    public string? Isbn { get; set; }

    /// <summary>书籍文件绝对路径。</summary>
    public string FilePath { get; set; } = "";

    public BookFormat Format { get; set; } = BookFormat.Unknown;

    public long FileSize { get; set; }

    /// <summary>快速内容哈希（大小 + 首尾分块），用于去重。</summary>
    public string FileHash { get; set; } = "";

    public DateTime AddedAt { get; set; } = DateTime.Now;

    public DateTime? LastOpenedAt { get; set; }

    /// <summary>固定版式的页数；重排版式为章节数（可空）。</summary>
    public int? TotalPages { get; set; }

    /// <summary>缓存封面的绝对路径（本地文件）。</summary>
    public string? CoverPath { get; set; }

    public int SourceId { get; set; }

    public bool IsFavorite { get; set; }

    /// <summary>漫画右到左翻页（日漫）默认值。</summary>
    public bool RtlComic { get; set; }

    /// <summary>文件名标签分类：语言（如 CN / JP），来自 [CN] [Japanese] 等方括号标签。</summary>
    public string? TagLanguage { get; set; }

    /// <summary>文件名标签分类：版式（Vert 窄版 / Horiz 宽版）。</summary>
    public string? TagLayout { get; set; }

    /// <summary>文件名标签分类：内容（Photo 图片 / Manga 漫画）。</summary>
    public string? TagContent { get; set; }

    /// <summary>文件名标签分类：分级（AllAges / R18 / R18G）。</summary>
    public string? TagRating { get; set; }

    public bool IsFixedLayout => Format.IsFixedLayout();

    public bool IsReflowable => Format.IsReflowable();
}

/// <summary>书籍 + 阅读进度的组合查询结果。</summary>
public sealed record BookWithProgress(Book Book, ReadingProgress? Progress)
{
    public double Percent => Progress?.Percent ?? 0;

    public bool HasProgress => Progress is not null && Progress.Percent > 0.001;
}
