using YueDuq.Core.Abstractions;
using YueDuq.Core.Models;
using YueDuq.Core.Utils;
using YueDuq.Data;
using YueDuq.Formats.Covers;

namespace YueDuq.Sources;

/// <summary>一次扫描的结果汇总。Updated 表示已改名 / 移动文件的同步数量。</summary>
public sealed record ScanResult(
    int Discovered,
    int Imported,
    int Skipped,
    IReadOnlyList<string> Errors,
    int Updated = 0)
{
    public static ScanResult Empty { get; } = new(0, 0, 0, []);
}

/// <summary>
/// 书库扫描导入：内容源 → 路径去重 → 内容哈希去重 → 解析元数据 → 入库 → 生成封面。
/// 扫描阶段按文件并行导入（哈希计算 / 元数据解析 / 封面生成为重 IO 与 CPU 操作）。
/// </summary>
public sealed class LibraryScanner(LibraryRepository repository, IBookParser parser)
{
    private const int MaxErrors = 50;

    /// <summary>并行导入的最大并发数（IO 与解析混合负载，限制在 2~8 之间）。</summary>
    private static int ImportParallelism => Math.Clamp(Environment.ProcessorCount, 2, 8);

    private readonly LibraryRepository _repository = repository;
    private readonly IBookParser _parser = parser;

    /// <summary>入库门闩：并行扫描时“最终查重 + 插入”必须原子，避免同内容副本同时通过哈希去重。</summary>
    private readonly SemaphoreSlim _insertGate = new(1, 1);

    /// <summary>把本地文件夹添加为内容源（已存在则复用）并立即扫描导入。</summary>
    public async Task<(BookSource Source, ScanResult Result)> AddFolderSourceAsync(
        string folderPath,
        string? name = null,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var fullPath = Path.GetFullPath(folderPath);
        var sources = await _repository.GetSourcesAsync(ct).ConfigureAwait(false);
        var source = sources.FirstOrDefault(
            s => string.Equals(s.Path, fullPath, StringComparison.OrdinalIgnoreCase));

        if (source is null)
        {
            source = await _repository.AddSourceAsync(new BookSource
            {
                Name = string.IsNullOrWhiteSpace(name) ? GetFolderDisplayName(fullPath) : name,
                Path = fullPath,
                Kind = SourceKind.LocalFolder,
                Enabled = true,
            }, ct).ConfigureAwait(false);
        }

        var result = await ScanSourceAsync(source, progress, ct).ConfigureAwait(false);
        return (source, result);
    }

    /// <summary>扫描单个内容源。</summary>
    public async Task<ScanResult> ScanSourceAsync(
        BookSource source,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(source.Path))
        {
            return new ScanResult(0, 0, 0, [$"目录不存在：{source.Path}"]);
        }

        var storage = new LocalFolderSource(source.Path, source.Name, source.Kind, source.Enabled);
        var result = await ScanAsync(storage, source.Id, progress, ct).ConfigureAwait(false);

        // 记录扫描时间（取消失败不影响结果）
        if (source.Id > 0)
        {
            try
            {
                source.LastScanAt = DateTime.Now;
                await _repository.UpdateSourceAsync(source, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 忽略扫描时间写入失败
            }
        }

        return result;
    }

    /// <summary>扫描全部启用的内容源。</summary>
    public async Task<ScanResult> ScanAllAsync(
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var sources = await _repository.GetSourcesAsync(ct).ConfigureAwait(false);
        int discovered = 0, imported = 0, skipped = 0, updated = 0;
        var errors = new List<string>();

        foreach (var source in sources.Where(s => s.Enabled))
        {
            var result = await ScanSourceAsync(source, progress, ct).ConfigureAwait(false);
            discovered += result.Discovered;
            imported += result.Imported;
            skipped += result.Skipped;
            updated += result.Updated;
            errors.AddRange(result.Errors.Take(MaxErrors - errors.Count));
        }

        return new ScanResult(discovered, imported, skipped, errors, updated);
    }

    private async Task<ScanResult> ScanAsync(
        IStorageSource source,
        int sourceId,
        IProgress<ScanProgress>? progress,
        CancellationToken ct)
    {
        // 1) 先枚举全部书籍文件（目录遍历很快；收集后即可安全并行导入）
        var files = new List<string>();
        await foreach (var file in source.EnumerateBookFilesAsync(ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            files.Add(file);
        }

        progress?.Report(new ScanProgress(files.Count, 0, 0, null));

        // 2) 并行导入：哈希、解析与封面生成为重 IO/CPU 操作，多线程显著提速
        var imported = 0;
        var updated = 0;
        var skipped = 0;
        var errors = new List<string>();
        var errorGate = new object();

        // 进度上报节流：避免每处理一个文件就回调（大量文件时会造成 UI 线程竞争）
        const int ProgressReportInterval = 8;
        var processed = 0;

        await Parallel.ForEachAsync(
            files,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = ImportParallelism,
                CancellationToken = ct,
            },
            async (file, token) =>
            {
                try
                {
                    var outcome = (await ImportCoreAsync(file, sourceId, token).ConfigureAwait(false)).Outcome;
                    switch (outcome)
                    {
                        case ImportOutcome.Imported:
                            Interlocked.Increment(ref imported);
                            break;
                        case ImportOutcome.Updated:
                            Interlocked.Increment(ref updated);
                            break;
                        default:
                            Interlocked.Increment(ref skipped);
                            break;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Interlocked.Increment(ref skipped);
                    lock (errorGate)
                    {
                        if (errors.Count < MaxErrors)
                        {
                            errors.Add($"{Path.GetFileName(file)}：{ex.Message}");
                        }
                    }
                }

                // 每处理 ProgressReportInterval 个文件上报一次进度，降低回调频率
                var count = Interlocked.Increment(ref processed);
                if (progress is not null && (count % ProgressReportInterval == 0 || count == files.Count))
                {
                    progress.Report(new ScanProgress(
                        files.Count,
                        Volatile.Read(ref imported),
                        Volatile.Read(ref skipped) + Volatile.Read(ref updated),
                        file));
                }
            })
            .ConfigureAwait(false);

        return new ScanResult(files.Count, imported, skipped, errors, updated);
    }

    /// <summary>
    /// 导入单个书籍文件。返回新入库或改名同步后的书籍；
    /// 因去重、格式不支持或文件不存在而跳过时返回 null。
    /// </summary>
    public async Task<Book?> ImportFileAsync(
        string filePath,
        int sourceId = 0,
        CancellationToken ct = default)
        => (await ImportCoreAsync(filePath, sourceId, ct).ConfigureAwait(false)).Book;

    private enum ImportOutcome
    {
        Skipped,
        Imported,
        Updated,
    }

    /// <summary>
    /// 导入核心流程：路径去重 → 哈希去重（命中时同步改名 / 移动） → 解析元数据 → 入库 → 生成封面。
    /// </summary>
    private async Task<(ImportOutcome Outcome, Book? Book)> ImportCoreAsync(
        string filePath,
        int sourceId,
        CancellationToken ct)
    {
        if (!File.Exists(filePath))
        {
            return (ImportOutcome.Skipped, null);
        }

        var format = BookFormatExtensions.FromExtension(Path.GetExtension(filePath));
        if (format == BookFormat.Unknown || !_parser.CanParse(format))
        {
            return (ImportOutcome.Skipped, null);
        }

        // 1) 路径去重
        if (await _repository.FindByPathAsync(filePath, ct).ConfigureAwait(false) is not null)
        {
            return (ImportOutcome.Skipped, null);
        }

        // 2) 内容哈希去重（同一本书的多个副本只入库一次）；先做无锁预检，重复文件直接跳过
        var hash = await FileHash.ComputeAsync(filePath, ct).ConfigureAwait(false);
        var hashMatch = await _repository.FindByHashAsync(hash, ct).ConfigureAwait(false);
        if (hashMatch is not null)
        {
            // 命中已有记录：旧路径文件已不存在且与新路径不同 → 文件已被改名 / 移动，同步记录
            if (!string.Equals(hashMatch.FilePath, filePath, StringComparison.OrdinalIgnoreCase)
                && !File.Exists(hashMatch.FilePath))
            {
                return await TrySyncRenamedAsync(hash, filePath, sourceId, ct).ConfigureAwait(false);
            }

            return (ImportOutcome.Skipped, null);
        }

        // 3) 解析元数据（重活放在门闩外，保证并行度）
        using var document = await _parser.OpenAsync(filePath, format, ct).ConfigureAwait(false);
        var metadata = document.Metadata;
        var fileInfo = new FileInfo(filePath);

        // 文件名方括号标签（如 [CN][Manga][R18]）
        var tags = FileTagParser.ParseFromFileName(Path.GetFileNameWithoutExtension(filePath));

        var book = new Book
        {
            Title = string.IsNullOrWhiteSpace(metadata.Title)
                ? Path.GetFileNameWithoutExtension(filePath)
                : metadata.Title,
            Author = metadata.Author,
            Publisher = metadata.Publisher,
            Language = metadata.Language,
            Description = metadata.Description,
            Series = metadata.Series,
            Volume = metadata.Volume,
            Isbn = metadata.Isbn,
            FilePath = filePath,
            Format = format,
            FileSize = fileInfo.Length,
            FileHash = hash,
            AddedAt = DateTime.Now,
            TotalPages = metadata.TotalPages,
            RtlComic = metadata.RtlComic,
            TagLanguage = tags.Language,
            TagLayout = tags.Layout,
            TagContent = tags.Content,
            TagRating = tags.Rating,
            SourceId = sourceId,
        };

        // 4) 入库：最终查重 + 插入必须原子（并行扫描时同内容副本可能同时到达这里）
        await _insertGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (await _repository.FindByHashAsync(hash, ct).ConfigureAwait(false) is not null)
            {
                return (ImportOutcome.Skipped, null);
            }

            await _repository.InsertBookAsync(book, ct).ConfigureAwait(false);
        }
        finally
        {
            _insertGate.Release();
        }

        // 5) 生成封面（失败不阻断导入）
        var coverPath = await CoverService
            .CreateCoverFileAsync(document, $"{book.Id}.jpg", ct)
            .ConfigureAwait(false);
        if (coverPath is not null)
        {
            book.CoverPath = coverPath;
            await _repository.UpdateBookAsync(book, ct).ConfigureAwait(false);
        }

        return (ImportOutcome.Imported, book);
    }

    /// <summary>
    /// 同步改名 / 移动：哈希命中的记录若其旧路径文件已不存在，
    /// 把记录更新到新路径，并按新文件名刷新标题（仅当原标题源自旧文件名）与分类标签；
    /// 阅读进度、收藏与封面保持不变。
    /// </summary>
    private async Task<(ImportOutcome Outcome, Book? Book)> TrySyncRenamedAsync(
        string hash,
        string filePath,
        int sourceId,
        CancellationToken ct)
    {
        await _insertGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // 门闩内取最新记录，避免并发扫描时重复同步
            var existing = await _repository.FindByHashAsync(hash, ct).ConfigureAwait(false);
            if (existing is null
                || string.Equals(existing.FilePath, filePath, StringComparison.OrdinalIgnoreCase)
                || File.Exists(existing.FilePath))
            {
                // 记录已消失 / 已同步到该路径 / 旧路径文件仍在（同内容副本）→ 无需处理
                return (ImportOutcome.Skipped, null);
            }

            var oldName = Path.GetFileNameWithoutExtension(existing.FilePath);
            if (string.Equals(existing.Title, oldName, StringComparison.Ordinal))
            {
                existing.Title = Path.GetFileNameWithoutExtension(filePath);
            }

            var tags = FileTagParser.ParseFromFileName(Path.GetFileNameWithoutExtension(filePath));
            existing.FilePath = filePath;
            existing.FileSize = new FileInfo(filePath).Length;
            existing.TagLanguage = tags.Language;
            existing.TagLayout = tags.Layout;
            existing.TagContent = tags.Content;
            existing.TagRating = tags.Rating;
            if (sourceId > 0)
            {
                existing.SourceId = sourceId;
            }

            await _repository.UpdateBookAsync(existing, ct).ConfigureAwait(false);
            return (ImportOutcome.Updated, existing);
        }
        finally
        {
            _insertGate.Release();
        }
    }

    /// <summary>
    /// 按文件名重新识别全部书籍的分类标签（回填存量书库）。
    /// 文件名是标签的唯一来源，因此覆盖重算；返回发生变化的书籍数量。
    /// </summary>
    public async Task<int> RebuildFileTagsAsync(
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var refs = await _repository.GetBookRefsAsync(ct).ConfigureAwait(false);
        var updates = new List<BookTagUpdate>(refs.Count);

        foreach (var bookRef in refs)
        {
            ct.ThrowIfCancellationRequested();
            var fileName = Path.GetFileName(bookRef.FilePath);
            var tags = FileTagParser.ParseFromFileName(Path.GetFileNameWithoutExtension(fileName));
            updates.Add(new BookTagUpdate(
                bookRef.Id, tags.Language, tags.Layout, tags.Content, tags.Rating));
            progress?.Report(fileName);
        }

        return await _repository.UpdateBookTagsBatchAsync(updates, ct).ConfigureAwait(false);
    }

    private static string GetFolderDisplayName(string fullPath)
    {
        var trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? fullPath : name;
    }
}
