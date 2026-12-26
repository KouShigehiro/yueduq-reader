using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using YueDuq.Core.Models;
using YueDuq.Core.Utils;
using YueDuq.Data;
using YueDuq.Formats;
using YueDuq.Sources;
using Xunit;

namespace YueDuq.Tests;

/// <summary>扫描导入端到端测试（真实解析 + SQLite + 封面生成）。</summary>
[Collection("AppPaths")]
public sealed class LibraryScannerTests : IDisposable
{
    private readonly string _root;
    private readonly LibraryRepository _repository;
    private readonly LibraryScanner _scanner;

    public LibraryScannerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "yueduq-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        AppPaths.OverrideRoot(Path.Combine(_root, "data"));
        AppPaths.EnsureCreated();

        var options = new DbContextOptionsBuilder<LibraryDbContext>()
            .UseSqlite($"Data Source={AppPaths.DatabasePath}")
            .Options;
        _repository = new LibraryRepository(new PooledDbContextFactory<LibraryDbContext>(options));
        _scanner = new LibraryScanner(_repository, new BookParserService());
    }

    [Fact]
    public async Task ImportFolder_Pdf_ImportsWithCover()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "books");
        SampleFiles.WriteMinimalPdf(Path.Combine(dir, "sample.pdf"));

        var (source, result) = await _scanner.AddFolderSourceAsync(dir);

        Assert.Equal(1, result.Discovered);
        Assert.Equal(1, result.Imported);
        Assert.Empty(result.Errors);

        var books = await _repository.GetBooksAsync();
        var book = Assert.Single(books).Book;
        Assert.Equal(BookFormat.Pdf, book.Format);
        Assert.Equal(1, book.TotalPages);
        Assert.Equal(source.Id, book.SourceId);
        Assert.NotNull(book.CoverPath);
        Assert.True(File.Exists(book.CoverPath));
    }

    [Fact]
    public async Task ImportFolder_Cbz_ImportsAllPagesWithCover()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "comics");
        SampleFiles.WriteMiniCbz(Path.Combine(dir, "mini.cbz"), pageCount: 3);

        var (_, result) = await _scanner.AddFolderSourceAsync(dir);

        Assert.Equal(1, result.Imported);
        Assert.Empty(result.Errors);

        var book = Assert.Single(await _repository.GetBooksAsync()).Book;
        Assert.Equal(BookFormat.Cbz, book.Format);
        Assert.Equal(3, book.TotalPages);
        Assert.NotNull(book.CoverPath);
        Assert.True(File.Exists(book.CoverPath));
    }

    [Fact]
    public async Task ImportFolder_Epub_ReadsMetadataAndChapters()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "epub");
        SampleFiles.WriteMiniEpub(Path.Combine(dir, "mini.epub"));

        var (_, result) = await _scanner.AddFolderSourceAsync(dir);

        Assert.Equal(1, result.Imported);
        Assert.Empty(result.Errors);

        var book = Assert.Single(await _repository.GetBooksAsync()).Book;
        Assert.Equal(BookFormat.Epub, book.Format);
        Assert.Equal("YueDuq 测试书", book.Title);
        Assert.Equal("测试作者", book.Author);
        Assert.Equal(2, book.TotalPages);
    }

    [Fact]
    public async Task Scan_Twice_SkipsAlreadyImported()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "again");
        SampleFiles.WriteMinimalPdf(Path.Combine(dir, "sample.pdf"));

        var (_, first) = await _scanner.AddFolderSourceAsync(dir);
        Assert.Equal(1, first.Imported);

        var second = await _scanner.ScanAllAsync();

        Assert.Equal(1, second.Discovered);
        Assert.Equal(0, second.Imported);
        Assert.Equal(1, second.Skipped);
        Assert.Empty(second.Errors);
    }

    [Fact]
    public async Task Scan_RenamedFile_SyncsPathTitleTagsAndKeepsProgress()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "renamed");
        var oldPath = Path.Combine(dir, "[CN][Manga] 旧名.cbz");
        SampleFiles.WriteMiniCbz(oldPath, pageCount: 2);

        var (_, first) = await _scanner.AddFolderSourceAsync(dir);
        Assert.Equal(1, first.Imported);
        Assert.Equal(0, first.Updated);

        var book = Assert.Single(await _repository.GetBooksAsync()).Book;
        await _repository.UpsertProgressAsync(new ReadingProgress
        {
            BookId = book.Id,
            PageIndex = 1,
            Percent = 0.5,
            UpdatedAt = DateTime.Now,
        });

        // 模拟用户在磁盘上把文件改名（内容不变）
        var newPath = Path.Combine(dir, "[JP][Manga] 新名.cbz");
        File.Move(oldPath, newPath);

        var second = await _scanner.ScanAllAsync();

        // 改名被识别为同步而非新增 / 跳过
        Assert.Equal(1, second.Updated);
        Assert.Equal(0, second.Imported);
        Assert.Equal(0, second.Skipped);

        // 同一条记录被更新到新路径，标题与标签跟随新文件名
        var refreshed = Assert.Single(await _repository.GetBooksAsync()).Book;
        Assert.Equal(book.Id, refreshed.Id);
        Assert.Equal(newPath, refreshed.FilePath);
        Assert.Equal("[JP][Manga] 新名", refreshed.Title);
        Assert.Equal("JP", refreshed.TagLanguage);
        Assert.Equal("Manga", refreshed.TagContent);

        // 阅读进度保留
        var progress = await _repository.GetProgressAsync(refreshed.Id);
        Assert.NotNull(progress);
        Assert.Equal(0.5, progress!.Percent);
    }

    [Fact]
    public async Task Scan_FileRenamedWhileOldPathStillExists_KeepsRecordUntouched()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "copies");
        var original = Path.Combine(dir, "原版.cbz");
        SampleFiles.WriteMiniCbz(original, pageCount: 2);

        var (_, first) = await _scanner.AddFolderSourceAsync(dir);
        Assert.Equal(1, first.Imported);

        // 同一内容的副本出现在同一目录（旧路径文件仍在）
        var copy = Path.Combine(dir, "副本.cbz");
        File.Copy(original, copy);

        var second = await _scanner.ScanAllAsync();

        // 旧路径文件仍在：原版走路径去重、副本走哈希去重，记录不被迁移
        Assert.Equal(0, second.Updated);
        Assert.Equal(2, second.Skipped);
        var book = Assert.Single(await _repository.GetBooksAsync()).Book;
        Assert.Equal(original, book.FilePath);
    }

    [Fact]
    public async Task ImportFolder_NestedDirectories_AreScannedRecursively()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "library");
        SampleFiles.WriteMinimalPdf(Path.Combine(dir, "a.pdf"));
        SampleFiles.WriteMiniCbz(Path.Combine(dir, "comics", "b.cbz"), pageCount: 2);

        var (_, result) = await _scanner.AddFolderSourceAsync(dir);

        Assert.Equal(2, result.Imported);
        Assert.Equal(2, await _repository.CountBooksAsync());
    }

    [Fact]
    public async Task ImportFolder_ManyMixedFiles_ImportsInParallelAndDeduplicates()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "batch");

        // 内容互不相同的 6 个 CBZ（页数不同 → 哈希不同）
        for (var i = 0; i < 6; i++)
        {
            SampleFiles.WriteMiniCbz(Path.Combine(dir, $"comic{i:D2}.cbz"), pageCount: 2 + i);
        }

        // 6 个内容完全相同的 PDF：并行导入时只应入库 1 本，其余跳过
        for (var i = 0; i < 6; i++)
        {
            SampleFiles.WriteMinimalPdf(Path.Combine(dir, $"dup{i:D2}.pdf"));
        }

        var (_, result) = await _scanner.AddFolderSourceAsync(dir);

        Assert.Equal(12, result.Discovered);
        Assert.Equal(7, result.Imported);
        Assert.Equal(5, result.Skipped);
        Assert.Empty(result.Errors);
        Assert.Equal(7, await _repository.CountBooksAsync());
    }

    [Fact]
    public async Task FileHash_IsStableAndDistinguishesContent()
    {
        var a = Path.Combine(_root, "hash-a.bin");
        var b = Path.Combine(_root, "hash-b.bin");
        await File.WriteAllBytesAsync(a, [1, 2, 3, 4, 5]);
        await File.WriteAllBytesAsync(b, [1, 2, 3, 4, 6]);

        var hashA1 = await FileHash.ComputeAsync(a);
        var hashA2 = await FileHash.ComputeAsync(a);
        var hashB = await FileHash.ComputeAsync(b);

        Assert.Equal(hashA1, hashA2);
        Assert.NotEqual(hashA1, hashB);
    }

    [Fact]
    public async Task ImportFile_FileNameTags_AreParsedIntoBook()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "tagged");
        SampleFiles.WriteMiniCbz(Path.Combine(dir, "[CN][Manga][R18] 测试漫画.cbz"), pageCount: 2);

        var (_, result) = await _scanner.AddFolderSourceAsync(dir);

        Assert.Equal(1, result.Imported);
        var book = Assert.Single(await _repository.GetBooksAsync()).Book;
        Assert.Equal("CN", book.TagLanguage);
        Assert.Equal("Manga", book.TagContent);
        Assert.Equal("R18", book.TagRating);
        Assert.Null(book.TagLayout);
    }

    [Fact]
    public async Task GetBooksAsync_FiltersByFileTags()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "filter");
        SampleFiles.WriteMiniCbz(Path.Combine(dir, "[CN][Manga] a.cbz"), pageCount: 2);
        SampleFiles.WriteMinimalPdf(Path.Combine(dir, "[JP][Photo] b.pdf"));

        var (_, result) = await _scanner.AddFolderSourceAsync(dir);
        Assert.Equal(2, result.Imported);

        var cn = await _repository.GetBooksAsync(tagLanguage: "CN");
        Assert.Equal("CN", Assert.Single(cn).Book.TagLanguage);

        var jp = await _repository.GetBooksAsync(tagLanguage: "JP", tagContent: "Photo");
        Assert.Equal("JP", Assert.Single(jp).Book.TagLanguage);

        Assert.Empty(await _repository.GetBooksAsync(tagRating: "R18"));

        var options = await _repository.GetTagOptionsAsync();
        Assert.Contains(options.Languages, l => l.Key == "CN" && l.Count == 1);
        Assert.Contains(options.Languages, l => l.Key == "JP" && l.Count == 1);
        Assert.Contains(options.Contents, c => c.Key == "Photo" && c.Count == 1);
    }

    [Fact]
    public async Task RebuildFileTags_BackfillsExistingBooks()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "backfill");
        SampleFiles.WriteMiniCbz(Path.Combine(dir, "[KR][Vert][R18G] x.cbz"), pageCount: 2);
        await _scanner.AddFolderSourceAsync(dir);

        var book = Assert.Single(await _repository.GetBooksAsync()).Book;

        // 模拟旧库：先清空标签
        await _repository.UpdateBookTagsBatchAsync([new BookTagUpdate(book.Id, null, null, null, null)]);
        Assert.Null((await _repository.GetBookAsync(book.Id))!.TagLanguage);

        var updated = await _scanner.RebuildFileTagsAsync();

        Assert.Equal(1, updated);
        var refreshed = await _repository.GetBookAsync(book.Id);
        // [KR] 为韩语的别名，归一化为规范键 KO
        Assert.Equal("KO", refreshed!.TagLanguage);
        Assert.Equal("Vert", refreshed.TagLayout);
        Assert.Equal("R18G", refreshed.TagRating);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // 清理失败不影响测试结果
        }
    }
}
