using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using YueDuq.Core.Models;
using YueDuq.Core.Utils;
using YueDuq.Data;
using YueDuq.Formats;
using YueDuq.Sources;
using Xunit;

namespace YueDuq.Tests;

/// <summary>首页查询测试：“继续阅读”与“已阅读”按进度互斥划分。</summary>
[Collection("AppPaths")]
public sealed class HomeQueryTests : IDisposable
{
    private readonly string _root;
    private readonly LibraryRepository _repository;
    private readonly LibraryScanner _scanner;

    public HomeQueryTests()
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
    public async Task FinishedAndContinueReading_AreDisjointByProgress()
    {
        await _repository.InitializeAsync();
        var dir = Path.Combine(_root, "books");
        SampleFiles.WriteMiniCbz(Path.Combine(dir, "finished.cbz"), pageCount: 2);
        SampleFiles.WriteMinimalPdf(Path.Combine(dir, "reading.pdf"));

        var (_, result) = await _scanner.AddFolderSourceAsync(dir);
        Assert.Equal(2, result.Imported);

        var books = await _repository.GetBooksAsync();
        var finished = books.Single(x => x.Book.Format == BookFormat.Cbz).Book;
        var reading = books.Single(x => x.Book.Format == BookFormat.Pdf).Book;

        // 一本读完（翻到最后一页，Percent=1.0），一本读到一半
        await _repository.UpsertProgressAsync(new ReadingProgress
        {
            BookId = finished.Id,
            PageIndex = 1,
            Percent = 1.0,
            UpdatedAt = DateTime.Now,
        });
        await _repository.UpsertProgressAsync(new ReadingProgress
        {
            BookId = reading.Id,
            PageIndex = 0,
            Percent = 0.42,
            UpdatedAt = DateTime.Now,
        });

        var finishedList = await _repository.GetFinishedBooksAsync();
        var readingList = await _repository.GetRecentReadingAsync();

        var finishedItem = Assert.Single(finishedList);
        Assert.Equal(finished.Id, finishedItem.Book.Id);

        var readingItem = Assert.Single(readingList);
        Assert.Equal(reading.Id, readingItem.Book.Id);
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
