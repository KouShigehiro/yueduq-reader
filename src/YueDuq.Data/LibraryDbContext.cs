using Microsoft.EntityFrameworkCore;
using YueDuq.Core.Models;

namespace YueDuq.Data;

public class LibraryDbContext : DbContext
{
    public LibraryDbContext(DbContextOptions<LibraryDbContext> options) : base(options)
    {
    }

    public DbSet<Book> Books => Set<Book>();
    public DbSet<BookSource> Sources => Set<BookSource>();
    public DbSet<ReadingProgress> Progress => Set<ReadingProgress>();
    public DbSet<Bookmark> Bookmarks => Set<Bookmark>();
    public DbSet<Annotation> Annotations => Set<Annotation>();
    public DbSet<BookCollection> Collections => Set<BookCollection>();
    public DbSet<CollectionBook> CollectionBooks => Set<CollectionBook>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Book>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(512);
            e.Property(x => x.Format).HasConversion<int>();
            e.Property(x => x.TagLanguage).HasMaxLength(32);
            e.Property(x => x.TagLayout).HasMaxLength(32);
            e.Property(x => x.TagContent).HasMaxLength(32);
            e.Property(x => x.TagRating).HasMaxLength(32);
            e.HasIndex(x => x.FilePath).IsUnique();
            e.HasIndex(x => x.FileHash);
            e.HasIndex(x => x.AddedAt);
            e.Ignore(x => x.IsFixedLayout);
            e.Ignore(x => x.IsReflowable);
        });

        modelBuilder.Entity<BookSource>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<int>();
            e.HasIndex(x => x.Path).IsUnique();
        });

        modelBuilder.Entity<ReadingProgress>(e =>
        {
            e.HasKey(x => x.BookId);
        });

        modelBuilder.Entity<Bookmark>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.BookId);
        });

        modelBuilder.Entity<Annotation>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Color).HasConversion<int>();
            e.HasIndex(x => x.BookId);
        });

        modelBuilder.Entity<BookCollection>(e =>
        {
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<CollectionBook>(e =>
        {
            e.HasKey(x => new { x.CollectionId, x.BookId });
        });
    }
}
