namespace YueDuq.Core.Reading;

/// <summary>统一的阅读位置，适用于重排与固定版式。</summary>
public readonly record struct ReadingLocation
{
    /// <summary>重排版式：章节索引；固定版式：0。</summary>
    public int ChapterIndex { get; init; }

    /// <summary>固定版式：页码；重排版式：0。</summary>
    public int PageIndex { get; init; }

    /// <summary>页内 / 章内相对位置（0..1）。</summary>
    public double OffsetRatio { get; init; }

    /// <summary>附加定位信息（选区锚点等）。</summary>
    public string? Locator { get; init; }

    public static ReadingLocation Start => new();

    public override string ToString() =>
        $"chapter={ChapterIndex}, page={PageIndex}, ratio={OffsetRatio:0.###}";
}

/// <summary>重排版式中的章节。</summary>
public sealed record BookChapter(int Index, string Title, string Href, int Level = 0);
