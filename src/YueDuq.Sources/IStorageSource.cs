using YueDuq.Core.Models;

namespace YueDuq.Sources;

/// <summary>内容源抽象：把“能提供书籍文件的地方”统一起来（本地目录 / 云同步目录 / 未来 OneDrive Graph）。</summary>
public interface IStorageSource
{
    string Name { get; }

    SourceKind Kind { get; }

    /// <summary>源根路径（本地目录形式）。</summary>
    string Path { get; }

    bool Enabled { get; }

    /// <summary>枚举源内所有受支持的书籍文件绝对路径。</summary>
    IAsyncEnumerable<string> EnumerateBookFilesAsync(CancellationToken ct = default);
}
