using System.Xml.Linq;

namespace YueDuq.Formats.Comic;

/// <summary>ComicInfo.xml 元数据（漫画归档事实标准）。</summary>
public sealed class ComicInfo
{
    public string? Title { get; init; }

    public string? Series { get; init; }

    public string? Number { get; init; }

    public string? Writer { get; init; }

    public string? Publisher { get; init; }

    public string? Summary { get; init; }

    public string? Language { get; init; }

    /// <summary>Manga 字段："Yes" / "YesAndRightToLeft" / "No"。</summary>
    public string? Manga { get; init; }

    public int? PageCount { get; init; }

    /// <summary>是否应使用右到左翻页（日漫）。</summary>
    public bool IsRightToLeft =>
        Manga is not null && Manga.Contains("RightToLeft", StringComparison.OrdinalIgnoreCase);

    public static ComicInfo? TryParse(byte[] xmlBytes)
    {
        try
        {
            using var stream = new MemoryStream(xmlBytes);
            var doc = XDocument.Load(stream);
            var root = doc.Root;
            if (root is null || !string.Equals(root.Name.LocalName, "ComicInfo", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string? Get(string name)
            {
                var value = root.Element(name)?.Value?.Trim();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }

            return new ComicInfo
            {
                Title = Get("Title"),
                Series = Get("Series"),
                Number = Get("Number"),
                Writer = Get("Writer"),
                Publisher = Get("Publisher"),
                Summary = Get("Summary"),
                Language = Get("LanguageISO"),
                Manga = Get("Manga"),
                PageCount = int.TryParse(Get("PageCount"), out var count) ? count : null,
            };
        }
        catch
        {
            return null;
        }
    }
}
