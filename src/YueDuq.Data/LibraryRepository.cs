using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using YueDuq.Core.Models;
using YueDuq.Core.Utils;

namespace YueDuq.Data;

/// <summary>某个标签值及其书籍数量。</summary>
public sealed record TagCount(string Key, int Count);

/// <summary>书库中各维度的可选文件名标签（仅包含实际存在的值）。</summary>
public sealed record TagOptions(
    IReadOnlyList<TagCount> Languages,
    IReadOnlyList<TagCount> Layouts,
    IReadOnlyList<TagCount> Contents,
    IReadOnlyList<TagCount> Ratings);

/// <summary>书名 + 文件路径（供文件名标签回填）。</summary>
public sealed record BookRef(int Id, string FilePath);

/// <summary>一本书的文件名标签更新值。</summary>
public sealed record BookTagUpdate(int Id, string? Language, string? Layout, string? Content, string? Rating);

/// <summary>书库仓储：书籍 / 内容源 / 合集。</summary>
public sealed class LibraryRepository(IDbContextFactory<LibraryDbContext> factory)
{
    private readonly IDbContextFactory<LibraryDbContext> _factory = factory;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        // 防御：SQLite 不会自动创建目录
        Directory.CreateDirectory(AppPaths.Root);

        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        await db.Database.EnsureCreatedAsync(ct).ConfigureAwait(false);
        await EnsureFileTagColumnsAsync(db, ct).ConfigureAwait(false);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 轻量 schema 升级：EnsureCreated 不会为已存在的旧库补列，
    /// 这里检测并补齐文件名标签四列（新库已包含，直接跳过）。
    /// </summary>
    private static async Task EnsureFileTagColumnsAsync(LibraryDbContext db, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            var connection = db.Database.GetDbConnection();

            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA table_info(Books);";
                await using var reader = await pragma.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    existing.Add(reader.GetString(1));
                }
            }

            if (existing.Count == 0)
            {
                // Books 表不存在（不应发生）：交给 EnsureCreated 处理，此处不强行改表
                return;
            }

            foreach (var column in new[] { "TagLanguage", "TagLayout", "TagContent", "TagRating" })
            {
                if (existing.Contains(column))
                {
                    continue;
                }

                // 列名来自上方内置白名单（非用户输入）；SQLite 不支持参数化列名
                await using var alter = connection.CreateCommand();
                alter.CommandText = "ALTER TABLE Books ADD COLUMN " + column + " TEXT NULL;";
                await alter.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    public async Task<List<BookWithProgress>> GetBooksAsync(
        string? search = null,
        int? collectionId = null,
        string sort = "added_desc",
        string? tagLanguage = null,
        string? tagLayout = null,
        string? tagContent = null,
        string? tagRating = null,
        CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);

        IQueryable<Book> books = db.Books;
        if (collectionId is int cid)
        {
            books = books.Where(b => db.CollectionBooks.Any(cb => cb.CollectionId == cid && cb.BookId == b.Id));
        }

        // 文件名标签筛选
        if (!string.IsNullOrEmpty(tagLanguage))
        {
            books = books.Where(b => b.TagLanguage == tagLanguage);
        }

        if (!string.IsNullOrEmpty(tagLayout))
        {
            books = books.Where(b => b.TagLayout == tagLayout);
        }

        if (!string.IsNullOrEmpty(tagContent))
        {
            books = books.Where(b => b.TagContent == tagContent);
        }

        if (!string.IsNullOrEmpty(tagRating))
        {
            books = books.Where(b => b.TagRating == tagRating);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            books = books.Where(b =>
                EF.Functions.Like(b.Title, $"%{s}%") ||
                (b.Author != null && EF.Functions.Like(b.Author, $"%{s}%")) ||
                (b.Series != null && EF.Functions.Like(b.Series, $"%{s}%")));
        }

        var joined =
            from b in books
            join p in db.Progress on b.Id equals p.BookId into pg
            from p in pg.DefaultIfEmpty()
            select new { Book = b, Progress = p };

        joined = sort switch
        {
            "title" => joined.OrderBy(x => x.Book.Title),
            "author" => joined.OrderBy(x => x.Book.Author).ThenBy(x => x.Book.Title),
            "recent" => joined.OrderByDescending(x => x.Book.LastOpenedAt).ThenByDescending(x => x.Book.AddedAt),
            _ => joined.OrderByDescending(x => x.Book.AddedAt),
        };

        // 排序后再投影为 BookWithProgress，单次物化避免中间列表分配
        return await joined
            .Select(x => new BookWithProgress(x.Book, x.Progress))
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    /// <summary>最近在读（有进度且最近打开）。</summary>
    public async Task<List<BookWithProgress>> GetRecentReadingAsync(int count = 8, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var list = await db.Progress
            .Where(p => p.Percent > 0.001 && p.Percent < 0.999)
            .OrderByDescending(p => p.UpdatedAt)
            .Take(count)
            .Join(db.Books, p => p.BookId, b => b.Id, (p, b) => new BookWithProgress(b, p))
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return list;
    }

    /// <summary>已读完（进度达到 100%，按最近阅读倒序）。</summary>
    public async Task<List<BookWithProgress>> GetFinishedBooksAsync(int count = 12, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var list = await db.Progress
            .Where(p => p.Percent >= 0.999)
            .OrderByDescending(p => p.UpdatedAt)
            .Take(count)
            .Join(db.Books, p => p.BookId, b => b.Id, (p, b) => new BookWithProgress(b, p))
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return list;
    }

    // ---------- 阅读进度 ----------

    /// <summary>喜爱的书籍（按最近打开 / 加入时间倒序，附阅读进度）。</summary>
    public async Task<List<BookWithProgress>> GetFavoriteBooksAsync(
        int count = 24,
        CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        // 单次连接查询，避免先取书再批量查进度的两次往返
        return await db.Books
            .Where(b => b.IsFavorite)
            .OrderByDescending(b => b.LastOpenedAt ?? b.AddedAt)
            .Take(count)
            .GroupJoin(
                db.Progress,
                b => b.Id,
                p => p.BookId,
                (b, pg) => new { Book = b, Progress = pg.DefaultIfEmpty().FirstOrDefault() })
            .Select(x => new BookWithProgress(x.Book, x.Progress))
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    /// <summary>读取某本书的阅读进度（不存在返回 null）。</summary>
    public async Task<ReadingProgress?> GetProgressAsync(int bookId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Progress.FirstOrDefaultAsync(p => p.BookId == bookId, ct).ConfigureAwait(false);
    }

    /// <summary>写入 / 更新阅读进度（每本书一条）。</summary>
    public async Task UpsertProgressAsync(ReadingProgress progress, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var existing = await db.Progress
            .FirstOrDefaultAsync(p => p.BookId == progress.BookId, ct)
            .ConfigureAwait(false);

        if (existing is null)
        {
            db.Progress.Add(progress);
        }
        else
        {
            existing.ChapterIndex = progress.ChapterIndex;
            existing.PageIndex = progress.PageIndex;
            existing.OffsetRatio = progress.OffsetRatio;
            existing.Percent = progress.Percent;
            existing.LocationText = progress.LocationText;
            existing.Zoom = progress.Zoom;
            existing.UpdatedAt = DateTime.Now;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task<Book?> GetBookAsync(int id, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Books.FirstOrDefaultAsync(b => b.Id == id, ct).ConfigureAwait(false);
    }

    public async Task<Book?> FindByPathAsync(string path, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Books.FirstOrDefaultAsync(b => b.FilePath == path, ct).ConfigureAwait(false);
    }

    public async Task<Book?> FindByHashAsync(string hash, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Books.FirstOrDefaultAsync(b => b.FileHash == hash, ct).ConfigureAwait(false);
    }

    public async Task<Book> InsertBookAsync(Book book, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.Books.Add(book);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return book;
    }

    public async Task UpdateBookAsync(Book book, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.Books.Update(book);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task TouchBookOpenedAsync(int bookId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        await db.Books
            .Where(b => b.Id == bookId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.LastOpenedAt, DateTime.Now), ct)
            .ConfigureAwait(false);
    }

    public async Task DeleteBookAsync(int id, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        await db.CollectionBooks.Where(cb => cb.BookId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Bookmarks.Where(b => b.BookId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Annotations.Where(a => a.BookId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Progress.Where(p => p.BookId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Books.Where(b => b.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountBooksAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Books.CountAsync(ct).ConfigureAwait(false);
    }

    // ---------- 文件名标签 ----------

    /// <summary>统计各维度实际存在的文件名标签及数量（用于书架筛选下拉）。</summary>
    public async Task<TagOptions> GetTagOptionsAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var languages = await CountTagsAsync(db, b => b.TagLanguage, ct).ConfigureAwait(false);
        var layouts = await CountTagsAsync(db, b => b.TagLayout, ct).ConfigureAwait(false);
        var contents = await CountTagsAsync(db, b => b.TagContent, ct).ConfigureAwait(false);
        var ratings = await CountTagsAsync(db, b => b.TagRating, ct).ConfigureAwait(false);
        return new TagOptions(languages, layouts, contents, ratings);
    }

    /// <summary>取全部书籍的 Id 与文件路径。</summary>
    public async Task<List<BookRef>> GetBookRefsAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Books
            .Select(b => new BookRef(b.Id, b.FilePath))
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    /// <summary>批量更新文件名标签（仅写入发生变化的书）。返回实际更新的书籍数量。</summary>
    public async Task<int> UpdateBookTagsBatchAsync(
        IReadOnlyList<BookTagUpdate> updates,
        CancellationToken ct = default)
    {
        if (updates.Count == 0)
        {
            return 0;
        }

        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var ids = updates.Select(u => u.Id).ToList();
        var books = await db.Books.Where(b => ids.Contains(b.Id)).ToListAsync(ct).ConfigureAwait(false);
        var map = updates.ToDictionary(u => u.Id);

        var changed = 0;
        foreach (var book in books)
        {
            var update = map[book.Id];
            if (book.TagLanguage == update.Language &&
                book.TagLayout == update.Layout &&
                book.TagContent == update.Content &&
                book.TagRating == update.Rating)
            {
                continue;
            }

            book.TagLanguage = update.Language;
            book.TagLayout = update.Layout;
            book.TagContent = update.Content;
            book.TagRating = update.Rating;
            changed++;
        }

        if (changed > 0)
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        return changed;
    }

    private static async Task<List<TagCount>> CountTagsAsync(
        LibraryDbContext db,
        Expression<Func<Book, string?>> selector,
        CancellationToken ct)
    {
        var rows = await db.Books
            .GroupBy(selector)
            .Select(g => new { Key = g.Key, Count = g.Count() })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows
            .Where(r => !string.IsNullOrEmpty(r.Key))
            .Select(r => new TagCount(r.Key!, r.Count))
            .ToList();
    }

    // ---------- 内容源 ----------

    public async Task<List<BookSource>> GetSourcesAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Sources.OrderBy(s => s.Id).ToListAsync(ct).ConfigureAwait(false);
    }

    public async Task<BookSource> AddSourceAsync(BookSource source, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.Sources.Add(source);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return source;
    }

    public async Task UpdateSourceAsync(BookSource source, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.Sources.Update(source);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>移除内容源；deleteBooks 为 true 时同时移除其下书籍记录。</summary>
    public async Task RemoveSourceAsync(int sourceId, bool deleteBooks, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        if (deleteBooks)
        {
            var ids = await db.Books.Where(b => b.SourceId == sourceId).Select(b => b.Id).ToListAsync(ct).ConfigureAwait(false);
            foreach (var id in ids)
            {
                await db.CollectionBooks.Where(cb => cb.BookId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                await db.Bookmarks.Where(b => b.BookId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                await db.Annotations.Where(a => a.BookId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                await db.Progress.Where(p => p.BookId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            }
            await db.Books.Where(b => b.SourceId == sourceId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        }
        await db.Sources.Where(s => s.Id == sourceId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountBooksInSourceAsync(int sourceId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Books.CountAsync(b => b.SourceId == sourceId, ct).ConfigureAwait(false);
    }

    // ---------- 合集 ----------

    public async Task<List<BookCollection>> GetCollectionsAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Collections.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToListAsync(ct).ConfigureAwait(false);
    }

    public async Task<BookCollection> AddCollectionAsync(string name, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var maxOrder = await db.Collections.AnyAsync(ct).ConfigureAwait(false)
            ? await db.Collections.MaxAsync(c => c.SortOrder, ct).ConfigureAwait(false)
            : 0;
        var collection = new BookCollection { Name = name.Trim(), SortOrder = maxOrder + 1 };
        db.Collections.Add(collection);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return collection;
    }

    public async Task RenameCollectionAsync(int id, string name, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        await db.Collections.Where(c => c.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, name.Trim()), ct)
            .ConfigureAwait(false);
    }

    public async Task DeleteCollectionAsync(int id, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        await db.CollectionBooks.Where(cb => cb.CollectionId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Collections.Where(c => c.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    public async Task AddBookToCollectionAsync(int collectionId, int bookId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        if (await db.CollectionBooks.AnyAsync(cb => cb.CollectionId == collectionId && cb.BookId == bookId, ct).ConfigureAwait(false))
        {
            return;
        }
        db.CollectionBooks.Add(new CollectionBook { CollectionId = collectionId, BookId = bookId });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task RemoveBookFromCollectionAsync(int collectionId, int bookId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        await db.CollectionBooks
            .Where(cb => cb.CollectionId == collectionId && cb.BookId == bookId)
            .ExecuteDeleteAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task<HashSet<int>> GetCollectionBookIdsAsync(int collectionId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var ids = await db.CollectionBooks.Where(cb => cb.CollectionId == collectionId)
            .Select(cb => cb.BookId).ToListAsync(ct).ConfigureAwait(false);
        return ids.ToHashSet();
    }
}
