using Microsoft.EntityFrameworkCore;
using YueDuq.Core.Models;

namespace YueDuq.Data;

/// <summary>阅读数据仓储：进度 / 书签 / 批注。</summary>
public sealed class ReadingDataRepository(IDbContextFactory<LibraryDbContext> factory)
{
    private readonly IDbContextFactory<LibraryDbContext> _factory = factory;

    // ---------- 进度 ----------

    public async Task<ReadingProgress?> GetProgressAsync(int bookId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Progress.FirstOrDefaultAsync(p => p.BookId == bookId, ct).ConfigureAwait(false);
    }

    public async Task SaveProgressAsync(ReadingProgress progress, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        progress.UpdatedAt = DateTime.Now;

        var existing = await db.Progress.FirstOrDefaultAsync(p => p.BookId == progress.BookId, ct).ConfigureAwait(false);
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
            existing.UpdatedAt = progress.UpdatedAt;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    // ---------- 书签 ----------

    public async Task<List<Bookmark>> GetBookmarksAsync(int bookId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Bookmarks.Where(b => b.BookId == bookId)
            .OrderBy(b => b.ChapterIndex).ThenBy(b => b.PageIndex).ThenBy(b => b.OffsetRatio)
            .ToListAsync(ct).ConfigureAwait(false);
    }

    public async Task<Bookmark> AddBookmarkAsync(Bookmark bookmark, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.Bookmarks.Add(bookmark);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return bookmark;
    }

    public async Task DeleteBookmarkAsync(int bookmarkId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        await db.Bookmarks.Where(b => b.Id == bookmarkId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    // ---------- 批注 ----------

    public async Task<List<Annotation>> GetAnnotationsAsync(int bookId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Annotations.Where(a => a.BookId == bookId)
            .OrderBy(a => a.ChapterIndex).ThenBy(a => a.PageIndex).ThenBy(a => a.Id)
            .ToListAsync(ct).ConfigureAwait(false);
    }

    public async Task<Annotation> AddAnnotationAsync(Annotation annotation, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        annotation.CreatedAt = DateTime.Now;
        annotation.UpdatedAt = annotation.CreatedAt;
        db.Annotations.Add(annotation);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return annotation;
    }

    public async Task UpdateAnnotationAsync(Annotation annotation, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        annotation.UpdatedAt = DateTime.Now;
        db.Annotations.Update(annotation);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteAnnotationAsync(int annotationId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        await db.Annotations.Where(a => a.Id == annotationId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountAnnotationsAsync(int bookId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Annotations.CountAsync(a => a.BookId == bookId, ct).ConfigureAwait(false);
    }
}
