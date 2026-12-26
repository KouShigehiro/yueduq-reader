using System.ComponentModel;
using YueDuq.Core.Models;

namespace YueDuq.App.ViewModels;

/// <summary>书架中单本书的展示模型（数据快照；收藏状态支持变更通知）。</summary>
public sealed class BookItemViewModel(BookWithProgress item) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public Book Book { get; } = item.Book;

    public ReadingProgress? Progress { get; } = item.Progress;

    public string Title => Book.Title;

    public string AuthorText => string.IsNullOrWhiteSpace(Book.Author) ? "未知作者" : Book.Author!;

    public string? CoverPath => Book.CoverPath;

    public string FormatText => Book.Format.DisplayName();

    public bool IsFavorite => Book.IsFavorite;

    /// <summary>卡片上展示的分类标签（如 "中文 · 漫画 · R18"）；无标签时为空串。</summary>
    public string TagText => string.Join(" · ", new[]
    {
        TagCatalog.DisplayName(Book.TagLanguage),
        TagCatalog.DisplayName(Book.TagLayout),
        TagCatalog.DisplayName(Book.TagContent),
        TagCatalog.DisplayName(Book.TagRating),
    }.Where(s => !string.IsNullOrEmpty(s)));

    public bool HasTagText => TagText.Length > 0;

    public double Percent => Progress?.Percent ?? 0;

    public bool HasProgress => Progress is { Percent: > 0.001 };

    /// <summary>0..100，用于 ProgressBar。</summary>
    public double PercentValue => Math.Clamp(Percent * 100, 0, 100);

    public string PercentText => Progress is { Percent: > 0.001 } ? $"{Percent * 100:0}% · 已读" : "";

    /// <summary>收藏状态在外部变更后通知 UI 刷新。</summary>
    public void RaiseFavoriteChanged()
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavorite)));

    /// <summary>继续阅读卡片上的进度描述。</summary>
    public string ProgressDetailText => Progress is null
        ? "尚未开始"
        : Book.IsFixedLayout
            ? $"第 {Progress.PageIndex + 1} 页 / {(Book.TotalPages is > 0 ? Book.TotalPages.Value.ToString() : "?")} 页"
            : $"{Percent * 100:0}%";

    /// <summary>已阅读卡片上的进度描述。</summary>
    public string FinishedDetailText => Book.IsFixedLayout && Book.TotalPages is > 0
        ? $"已读完 · 共 {Book.TotalPages} 页"
        : "已读完 · 100%";
}
