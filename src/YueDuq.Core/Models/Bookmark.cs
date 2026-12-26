namespace YueDuq.Core.Models;

/// <summary>书签。</summary>
public class Bookmark
{
    public int Id { get; set; }

    public int BookId { get; set; }

    public int ChapterIndex { get; set; }

    public int PageIndex { get; set; }

    public double OffsetRatio { get; set; }

    /// <summary>书签标签（如“第 12 页”或章节名）。</summary>
    public string Label { get; set; } = "";

    /// <summary>摘录片段（可选）。</summary>
    public string? Snippet { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
