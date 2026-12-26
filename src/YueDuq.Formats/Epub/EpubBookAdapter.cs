using System.Text;
using VersOne.Epub;
using VersOne.Epub.Options;
using YueDuq.Core.Abstractions;
using YueDuq.Core.Models;
using YueDuq.Core.Reading;

namespace YueDuq.Formats.Epub;

/// <summary>EPUB 文档适配器：把 VersOne.Epub 的 EpubBook 包装为统一文档模型。</summary>
public sealed class EpubBookAdapter : IReflowableBook
{
    private readonly EpubBook _book;
    private readonly List<BookChapter> _chapters;

    private EpubBookAdapter(EpubBook book, Book metadata, List<BookChapter> chapters)
    {
        _book = book;
        Metadata = metadata;
        _chapters = chapters;
    }

    public Book Metadata { get; }

    public BookFormat Format => BookFormat.Epub;

    public IReadOnlyList<BookChapter> Chapters => _chapters;

    public static async Task<EpubBookAdapter> OpenAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("找不到 EPUB 文件。", filePath);
        }

        // RELAXED：忽略现实中常见的轻微规范问题；ReadBookAsync 完全加载内容与目录。
        // 自行打开 FileStream 并传入流重载：VersOne 在解析失败路径上不释放内部句柄，
        // 由我方 using 兜底保证文件句柄始终释放（否则文件会被锁定无法删除/覆盖）。
        await using var stream = new FileStream(
            filePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024, useAsync: true);
        var book = await EpubReader.ReadBookAsync(stream, EpubReaderOptionsPreset.RELAXED).ConfigureAwait(false)
            ?? throw new InvalidDataException("EPUB 解析失败：未能读取书籍内容。");

        // 导航标题 -> 文件路径映射（扁平化目录树）
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        FlattenNavigation(book.Navigation, titles);

        var chapters = new List<BookChapter>(book.ReadingOrder.Count);
        for (int i = 0; i < book.ReadingOrder.Count; i++)
        {
            var file = book.ReadingOrder[i];
            var href = file.FilePath ?? "";
            var title = titles.TryGetValue(href, out var navTitle) && !string.IsNullOrWhiteSpace(navTitle)
                ? navTitle
                : $"第 {i + 1} 章";
            chapters.Add(new BookChapter(i, title, href));
        }

        // 极端情况下阅读顺序为空：退化为单章提示
        if (chapters.Count == 0)
        {
            chapters.Add(new BookChapter(0, "正文", ""));
        }

        var title2 = string.IsNullOrWhiteSpace(book.Title)
            ? Path.GetFileNameWithoutExtension(filePath)
            : book.Title.Trim();

        var metadata = new Book
        {
            Title = title2,
            Author = ResolveAuthor(book),
            Description = string.IsNullOrWhiteSpace(book.Description) ? null : book.Description.Trim(),
            FilePath = filePath,
            Format = BookFormat.Epub,
            FileSize = new FileInfo(filePath).Length,
            TotalPages = chapters.Count,
        };

        return new EpubBookAdapter(book, metadata, chapters);
    }

    public Task<byte[]?> GetCoverAsync(CancellationToken ct = default)
        => Task.FromResult(_book.CoverImage);

    public Task<string> GetChapterHtmlAsync(int chapterIndex, CancellationToken ct = default)
    {
        ValidateChapter(chapterIndex);
        return Task.FromResult(_book.ReadingOrder[chapterIndex].Content ?? "");
    }

    public Task<BookResource?> GetResourceAsync(int chapterIndex, string href, CancellationToken ct = default)
    {
        ValidateChapter(chapterIndex);

        var basePath = _book.ReadingOrder[chapterIndex].FilePath ?? "";
        var resolved = ResolveRelativePath(basePath, href);
        if (resolved.Length == 0)
        {
            return Task.FromResult<BookResource?>(null);
        }

        var content = _book.Content;

        if (content.Images.TryGetLocalFileByFilePath(resolved, out var image) && image is not null)
        {
            return Task.FromResult<BookResource?>(ToResource(image));
        }

        if (content.Css.TryGetLocalFileByFilePath(resolved, out var css) && css is not null)
        {
            return Task.FromResult<BookResource?>(ToResource(css));
        }

        if (content.Fonts.TryGetLocalFileByFilePath(resolved, out var font) && font is not null)
        {
            return Task.FromResult<BookResource?>(ToResource(font));
        }

        if (content.AllFiles.TryGetLocalFileByFilePath(resolved, out var any) && any is not null)
        {
            return Task.FromResult<BookResource?>(ToResource(any));
        }

        return Task.FromResult<BookResource?>(null);
    }

    private static BookResource? ToResource(EpubLocalContentFile file)
    {
        var mime = string.IsNullOrWhiteSpace(file.ContentMimeType) ? "application/octet-stream" : file.ContentMimeType;
        return file switch
        {
            EpubLocalByteContentFile bytes => new BookResource(mime, bytes.Content),
            EpubLocalTextContentFile text => new BookResource(mime, Encoding.UTF8.GetBytes(text.Content ?? "")),
            _ => null,
        };
    }

    private static string? ResolveAuthor(EpubBook book)
    {
        if (book.AuthorList.Count > 0)
        {
            var names = book.AuthorList.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();
            if (names.Count > 0) return string.Join("、", names);
        }

        return string.IsNullOrWhiteSpace(book.Author) ? null : book.Author.Trim();
    }

    private static void FlattenNavigation(List<EpubNavigationItem>? items, Dictionary<string, string> map)
    {
        if (items is null) return;

        foreach (var item in items)
        {
            var path = item.HtmlContentFile?.FilePath;
            if (string.IsNullOrWhiteSpace(path) && item.Link is not null)
            {
                path = item.Link.ContentFilePath;
            }

            if (!string.IsNullOrWhiteSpace(path) && !string.IsNullOrWhiteSpace(item.Title))
            {
                map.TryAdd(path, item.Title.Trim());
            }

            FlattenNavigation(item.NestedItems, map);
        }
    }

    /// <summary>把 href 相对 href 所在文件路径解析为 EPUB 包内绝对路径（处理 ./ 与 ../）。</summary>
    internal static string ResolveRelativePath(string baseFilePath, string href)
    {
        // 去掉锚点与查询串
        var hashIndex = href.IndexOf('#');
        if (hashIndex >= 0) href = href[..hashIndex];
        var queryIndex = href.IndexOf('?');
        if (queryIndex >= 0) href = href[..queryIndex];
        if (href.Length == 0) return "";

        string combined;
        if (href.StartsWith('/'))
        {
            combined = href.TrimStart('/');
        }
        else
        {
            var slashIndex = baseFilePath.LastIndexOf('/');
            var baseDir = slashIndex >= 0 ? baseFilePath[..(slashIndex + 1)] : "";
            combined = baseDir + href;
        }

        // 规范化路径段
        var stack = new List<string>();
        foreach (var segment in combined.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment == "..")
            {
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                continue;
            }
            stack.Add(segment);
        }

        return string.Join('/', stack);
    }

    private void ValidateChapter(int chapterIndex)
    {
        if (chapterIndex < 0 || chapterIndex >= _book.ReadingOrder.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(chapterIndex), $"章节越界：{chapterIndex}");
        }
    }

    public void Dispose()
    {
        // VersOne.Epub 已在打开时读取全部内容，无需释放资源
    }
}
