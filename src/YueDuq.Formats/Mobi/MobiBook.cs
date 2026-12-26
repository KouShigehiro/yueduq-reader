using System.Text.RegularExpressions;
using YueDuq.Core.Abstractions;
using YueDuq.Core.Models;
using YueDuq.Core.Reading;
using YueDuq.Formats.Epub;

namespace YueDuq.Formats.Mobi;

/// <summary>
/// MOBI 文档：自研解析正文与元数据；纯 KF8/AZW3 经 Calibre 转换为 EPUB 后走 EPUB 适配器。
/// </summary>
public sealed partial class MobiBook : IReflowableBook
{
    private readonly List<BookChapter> _chapters;
    private readonly List<string> _chapterHtml;
    private readonly byte[]? _coverImage;

    private MobiBook(Book metadata, List<BookChapter> chapters, List<string> chapterHtml, byte[]? coverImage)
    {
        Metadata = metadata;
        _chapters = chapters;
        _chapterHtml = chapterHtml;
        _coverImage = coverImage;
    }

    public Book Metadata { get; }

    public BookFormat Format => Metadata.Format;

    public IReadOnlyList<BookChapter> Chapters => _chapters;

    /// <summary>
    /// 打开 MOBI/AZW3。可能返回 MobiBook，也可能在 KF8 转换后返回 EpubBookAdapter。
    /// </summary>
    public static async Task<IReflowableBook> OpenAsync(string filePath, BookFormat format, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("找不到 MOBI 文件。", filePath);
        }

        var data = await Task.Run(() => MobiReader.Read(filePath), ct).ConfigureAwait(false);

        // 纯 KF8/AZW3（或正文解析失败）：走 Calibre 兜底
        if (data.IsKf8Only || string.IsNullOrWhiteSpace(data.Html))
        {
            var converted = await CalibreConverter.TryConvertToEpubAsync(filePath, ct).ConfigureAwait(false);
            if (converted is not null)
            {
                return await EpubBookAdapter.OpenAsync(converted, ct).ConfigureAwait(false);
            }

            throw new NotSupportedException(data.IsKf8Only
                ? "该 AZW3 / KF8 文件需要使用 Calibre（ebook-convert）转换后才能阅读，请安装 Calibre 后重试。"
                : "无法解析该 MOBI 文件的正文内容。");
        }

        var parts = SplitByPageBreak(data.Html);

        var chapters = new List<BookChapter>(parts.Count);
        for (int i = 0; i < parts.Count; i++)
        {
            var title = parts.Count > 1 ? $"第 {i + 1} 节" : "正文";
            chapters.Add(new BookChapter(i, title, $"mobi://chapter/{i}"));
        }

        var metadata = new Book
        {
            Title = data.Title,
            Author = data.Author,
            Publisher = data.Publisher,
            Description = data.Description,
            Isbn = data.Isbn,
            FilePath = filePath,
            Format = format,
            FileSize = new FileInfo(filePath).Length,
            TotalPages = chapters.Count,
        };

        return new MobiBook(metadata, chapters, parts, data.CoverImage);
    }

    public Task<byte[]?> GetCoverAsync(CancellationToken ct = default)
        => Task.FromResult(_coverImage);

    public Task<string> GetChapterHtmlAsync(int chapterIndex, CancellationToken ct = default)
    {
        ValidateChapter(chapterIndex);
        return Task.FromResult(_chapterHtml[chapterIndex]);
    }

    public Task<BookResource?> GetResourceAsync(int chapterIndex, string href, CancellationToken ct = default)
    {
        // V1：MOBI 内嵌图片资源暂不解析（后续里程碑补充）
        ValidateChapter(chapterIndex);
        return Task.FromResult<BookResource?>(null);
    }

    private static List<string> SplitByPageBreak(string html)
    {
        var parts = PageBreakRegex()
            .Split(html)
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .ToList();

        return parts.Count > 0 ? parts : [html];
    }

    private void ValidateChapter(int chapterIndex)
    {
        if (chapterIndex < 0 || chapterIndex >= _chapters.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(chapterIndex), $"章节越界：{chapterIndex}");
        }
    }

    [GeneratedRegex("<mbp:pagebreak[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PageBreakRegex();

    public void Dispose()
    {
        // 正文已全部加载到内存，无需释放资源
    }
}
