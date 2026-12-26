namespace YueDuq.Core.Models;

public enum SourceKind
{
    /// <summary>本地文件夹。</summary>
    LocalFolder = 0,

    /// <summary>云盘同步文件夹（iCloud / OneDrive 等）。</summary>
    SyncedCloud = 1,
}

/// <summary>书库内容源。</summary>
public class BookSource
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    /// <summary>根目录绝对路径。</summary>
    public string Path { get; set; } = "";

    public SourceKind Kind { get; set; }

    public bool Enabled { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public DateTime? LastScanAt { get; set; }

    public override string ToString() => $"{Name} ({Path})";
}
