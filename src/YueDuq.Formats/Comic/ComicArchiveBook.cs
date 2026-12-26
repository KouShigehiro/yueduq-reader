using SharpCompress.Archives;
using SharpCompress.Readers;
using YueDuq.Core.Abstractions;
using YueDuq.Core.Models;
using YueDuq.Core.Utils;
using YueDuq.Formats.Rendering;

namespace YueDuq.Formats.Comic;

/// <summary>漫画归档（ZIP / CBZ / RAR / CBR）：自然排序后逐页读取图片。</summary>
public sealed class ComicArchiveBook : IFixedLayoutBook
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".webp", ".bmp", ".avif",
    };

    private readonly string _filePath;
    private readonly List<string> _pageKeys;
    private readonly Dictionary<string, IArchiveEntry> _entryMap;
    private readonly IArchive _archive;

    private ComicArchiveBook(
        string filePath,
        Book metadata,
        List<string> pageKeys,
        IArchive archive,
        Dictionary<string, IArchiveEntry> entryMap)
    {
        _filePath = filePath;
        Metadata = metadata;
        _pageKeys = pageKeys;
        _archive = archive;
        _entryMap = entryMap;
    }

    public Book Metadata { get; }

    public BookFormat Format => Metadata.Format;

    public int PageCount => _pageKeys.Count;

    public static Task<ComicArchiveBook> OpenAsync(string filePath, BookFormat format, CancellationToken ct = default)
        => Task.Run(() => Open(filePath, format), ct);

    private static ComicArchiveBook Open(string filePath, BookFormat format)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("找不到漫画归档文件。", filePath);
        }

        // 归档句柄在书籍生命周期内保持打开，避免每页渲染都重新解析归档目录
        var archive = ArchiveFactory.Open(filePath, new ReaderOptions());

        var keys = new List<string>();
        var entryMap = new Dictionary<string, IArchiveEntry>(StringComparer.Ordinal);
        ComicInfo? comicInfo = null;
        bool encrypted = false;

        foreach (var entry in archive.Entries)
        {
            if (entry.IsDirectory) continue;

            var key = entry.Key ?? "";
            var name = Path.GetFileName(key);
            if (string.IsNullOrEmpty(name) || name.StartsWith('.')) continue;

            // 排除 macOS 资源分支与系统杂物
            if (key.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)) continue;

            var extension = Path.GetExtension(name);
            if (ImageExtensions.Contains(extension))
            {
                if (entry.IsEncrypted) encrypted = true;
                keys.Add(key);
                entryMap[key] = entry;
            }
            else if (name.Equals("ComicInfo.xml", StringComparison.OrdinalIgnoreCase) && !entry.IsEncrypted)
            {
                using var entryStream = entry.OpenEntryStream();
                using var buffer = new MemoryStream();
                entryStream.CopyTo(buffer);
                comicInfo = ComicInfo.TryParse(buffer.ToArray());
            }
        }

        if (keys.Count == 0)
        {
            archive.Dispose();
            throw encrypted
                ? new InvalidDataException("加密的漫画归档暂不支持。")
                : new InvalidDataException($"归档中没有找到图片页面：{filePath}");
        }

        keys.Sort(NaturalStringComparer.Instance);

        var title = comicInfo?.Title;
        if (string.IsNullOrWhiteSpace(title))
        {
            title = !string.IsNullOrWhiteSpace(comicInfo?.Series)
                ? (string.IsNullOrWhiteSpace(comicInfo.Number) ? comicInfo.Series : $"{comicInfo.Series} 第{comicInfo.Number}话")
                : Path.GetFileNameWithoutExtension(filePath);
        }

        var metadata = new Book
        {
            Title = title!,
            Author = comicInfo?.Writer,
            Publisher = comicInfo?.Publisher,
            Description = comicInfo?.Summary,
            Language = comicInfo?.Language,
            Series = comicInfo?.Series,
            Volume = comicInfo?.Number,
            FilePath = filePath,
            Format = format,
            FileSize = new FileInfo(filePath).Length,
            TotalPages = keys.Count,
            RtlComic = comicInfo?.IsRightToLeft ?? false,
        };

        return new ComicArchiveBook(filePath, metadata, keys, archive, entryMap);
    }

    public Task<byte[]?> GetCoverAsync(CancellationToken ct = default)
        => Task.FromResult<byte[]?>(null);

    public Task<PageSize?> GetPageSizeAsync(int pageIndex, CancellationToken ct = default)
        => Task.Run<PageSize?>(() =>
        {
            ValidatePage(pageIndex);
            var raw = ReadPageBytes(pageIndex);
            return ImageRendering.TryGetImageSize(raw);
        }, ct);

    public Task<byte[]> RenderPageAsync(int pageIndex, PageRenderOptions options, CancellationToken ct = default)
        => Task.Run(() =>
        {
            ValidatePage(pageIndex);
            var raw = ReadPageBytes(pageIndex);
            return ImageRendering.NormalizeToJpeg(raw, options)
                ?? throw new InvalidDataException($"页面图片解码失败：{_pageKeys[pageIndex]}");
        }, ct);

    /// <summary>从归档中读取指定页的原始图片字节。</summary>
    private byte[] ReadPageBytes(int pageIndex)
    {
        var key = _pageKeys[pageIndex];
        if (!_entryMap.TryGetValue(key, out var entry))
        {
            throw new InvalidDataException($"归档条目丢失：{key}");
        }

        using var entryStream = entry.OpenEntryStream();
        using var buffer = new MemoryStream(entry.Size is > 0 and < int.MaxValue ? (int)entry.Size : 0);
        entryStream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private void ValidatePage(int pageIndex)
    {
        if (pageIndex < 0 || pageIndex >= PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), $"页码越界：{pageIndex}（共 {PageCount} 页）");
        }
    }

    public void Dispose()
    {
        _archive.Dispose();
    }
}
