using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using YueDuq.Core.Utils;
using YueDuq.Data;
using Xunit;

namespace YueDuq.Tests;

/// <summary>数据库 schema 轻量升级测试：旧库缺失文件名标签列时应自动补齐。</summary>
[Collection("AppPaths")]
public sealed class LibraryMigrationTests : IDisposable
{
    private readonly string _root;

    public LibraryMigrationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "yueduq-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        AppPaths.OverrideRoot(Path.Combine(_root, "data"));
        AppPaths.EnsureCreated();
    }

    [Fact]
    public async Task InitializeAsync_LegacyDatabase_GainsFileTagColumns()
    {
        // 模拟旧版数据库：Books 表存在但没有任何 Tag 列
        await using (var connection = new SqliteConnection($"Data Source={AppPaths.DatabasePath}"))
        {
            await connection.OpenAsync();
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE Books (
                    Id INTEGER NOT NULL CONSTRAINT PK_Books PRIMARY KEY AUTOINCREMENT,
                    Title TEXT NULL,
                    FilePath TEXT NOT NULL DEFAULT '',
                    Format INTEGER NOT NULL DEFAULT 0,
                    FileSize INTEGER NOT NULL DEFAULT 0,
                    FileHash TEXT NOT NULL DEFAULT '',
                    AddedAt TEXT NOT NULL DEFAULT '2024-01-01 00:00:00',
                    SourceId INTEGER NOT NULL DEFAULT 0,
                    IsFavorite INTEGER NOT NULL DEFAULT 0,
                    RtlComic INTEGER NOT NULL DEFAULT 0);
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<LibraryDbContext>()
            .UseSqlite($"Data Source={AppPaths.DatabasePath}")
            .Options;
        var repository = new LibraryRepository(new PooledDbContextFactory<LibraryDbContext>(options));

        await repository.InitializeAsync();

        var columns = new List<string>();
        await using (var connection = new SqliteConnection($"Data Source={AppPaths.DatabasePath}"))
        {
            await connection.OpenAsync();
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA table_info(Books);";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                columns.Add(reader.GetString(1));
            }
        }

        Assert.Contains("TagLanguage", columns);
        Assert.Contains("TagLayout", columns);
        Assert.Contains("TagContent", columns);
        Assert.Contains("TagRating", columns);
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
