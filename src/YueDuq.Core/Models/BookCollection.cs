namespace YueDuq.Core.Models;

/// <summary>合集（书架分组）。</summary>
public class BookCollection
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int SortOrder { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>合集与书籍的多对多关系。</summary>
public class CollectionBook
{
    public int CollectionId { get; set; }

    public int BookId { get; set; }
}
