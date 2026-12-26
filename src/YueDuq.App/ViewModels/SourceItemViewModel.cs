using YueDuq.Core.Models;

namespace YueDuq.App.ViewModels;

/// <summary>内容源列表项展示模型（加载时构建的不可变快照）。</summary>
public sealed class SourceItemViewModel(BookSource source, int bookCount)
{
    public BookSource Source { get; } = source;

    public string Name => Source.Name;

    public string Path => Source.Path;

    public string KindText => Source.Kind switch
    {
        SourceKind.SyncedCloud => "云同步文件夹",
        _ => "本地文件夹",
    };

    public int BookCount { get; } = bookCount;

    public string MetaText =>
        $"{KindText} · {(BookCount > 0 ? $"{BookCount} 本书" : "暂无书籍")} · " +
        $"最近扫描：{(Source.LastScanAt is { } time ? time.ToString("yyyy-MM-dd HH:mm") : "从未扫描")}";
}
