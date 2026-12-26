namespace YueDuq.Core.Models;

public enum AnnotationColor
{
    Yellow = 0,
    Green = 1,
    Blue = 2,
    Pink = 3,
}

/// <summary>批注（高亮 + 笔记）。</summary>
public class Annotation
{
    public int Id { get; set; }

    public int BookId { get; set; }

    public int ChapterIndex { get; set; }

    public int PageIndex { get; set; }

    public AnnotationColor Color { get; set; } = AnnotationColor.Yellow;

    /// <summary>高亮选中的文本。</summary>
    public string SelectedText { get; set; } = "";

    /// <summary>选区的上下文前缀（用于重新定位）。</summary>
    public string? Prefix { get; set; }

    /// <summary>选区的上下文后缀（用于重新定位）。</summary>
    public string? Suffix { get; set; }

    /// <summary>用户笔记内容。</summary>
    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
