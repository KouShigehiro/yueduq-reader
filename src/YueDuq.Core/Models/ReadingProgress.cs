namespace YueDuq.Core.Models;

/// <summary>一本书的阅读进度（每本一条）。</summary>
public class ReadingProgress
{
    public int BookId { get; set; }

    /// <summary>重排版式：章节索引。</summary>
    public int ChapterIndex { get; set; }

    /// <summary>固定版式：页码（0 基）。</summary>
    public int PageIndex { get; set; }

    /// <summary>章内相对位置（0..1），用于恢复滚动位置。</summary>
    public double OffsetRatio { get; set; }

    /// <summary>整本进度（0..1）。</summary>
    public double Percent { get; set; }

    /// <summary>额外定位信息（例如选区锚点、CFI 风格字符串）。</summary>
    public string? LocationText { get; set; }

    public float Zoom { get; set; } = 1f;

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
