using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using YueDuq.Core.Abstractions;
using YueDuq.Core.Models;
using YueDuq.Data;
using YueDuq.Sources;

namespace YueDuq.App.ViewModels;

/// <summary>标签筛选下拉项；Key 为 null 表示“全部”。</summary>
public sealed record TagFilterOption(string? Key, string Display);

/// <summary>书架页视图模型：网格列表、搜索排序、文件夹导入、文件名标签筛选。</summary>
public sealed partial class BookshelfViewModel(LibraryRepository repository, LibraryScanner scanner) : ObservableObject
{
    private readonly LibraryRepository _repository = repository;
    private readonly LibraryScanner _scanner = scanner;

    private bool _suppressFilterReload;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsImporting { get; set; }

    [ObservableProperty]
    public partial string? ImportStatus { get; set; }

    [ObservableProperty]
    public partial string? ImportResult { get; set; }

    [ObservableProperty]
    public partial bool IsImportResultOpen { get; set; }

    [ObservableProperty]
    public partial string? SearchText { get; set; }

    [ObservableProperty]
    public partial int SortIndex { get; set; }

    [ObservableProperty]
    public partial string? TotalText { get; set; }

    [ObservableProperty]
    public partial bool HasBooks { get; set; }

    [ObservableProperty]
    public partial bool ShowEmptyState { get; set; }

    /// <summary>筛选/搜索无结果时显示提示。</summary>
    [ObservableProperty]
    public partial bool ShowNoResults { get; set; }

    // 文件名标签筛选（null = 全部）
    [ObservableProperty]
    public partial string? TagLanguageFilter { get; set; }

    [ObservableProperty]
    public partial string? TagLayoutFilter { get; set; }

    [ObservableProperty]
    public partial string? TagContentFilter { get; set; }

    [ObservableProperty]
    public partial string? TagRatingFilter { get; set; }

    [ObservableProperty]
    public partial bool HasTagFilters { get; set; }

    public ObservableCollection<BookItemViewModel> Books { get; } = [];

    // 标签筛选下拉选项（含“全部”项）
    public ObservableCollection<TagFilterOption> LanguageOptions { get; } = [];

    public ObservableCollection<TagFilterOption> LayoutOptions { get; } = [];

    public ObservableCollection<TagFilterOption> ContentOptions { get; } = [];

    public ObservableCollection<TagFilterOption> RatingOptions { get; } = [];

    /// <summary>筛选选项已刷新（视图据此同步下拉选中项）。</summary>
    public event EventHandler? TagOptionsChanged;

    /// <summary>请求打开一本书（阅读器接口，M2/M3 接入）。</summary>
    public event EventHandler<BookItemViewModel>? OpenBookRequested;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var sortKey = SortIndex switch
            {
                1 => "title",
                2 => "author",
                3 => "recent",
                _ => "added_desc",
            };

            var books = await _repository.GetBooksAsync(
                string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
                collectionId: null,
                sortKey,
                tagLanguage: TagLanguageFilter,
                tagLayout: TagLayoutFilter,
                tagContent: TagContentFilter,
                tagRating: TagRatingFilter).ConfigureAwait(true);

            Books.Clear();
            foreach (var item in books)
            {
                Books.Add(new BookItemViewModel(item));
            }

            HasBooks = Books.Count > 0;
            var total = await _repository.CountBooksAsync().ConfigureAwait(true);
            var hasQuery = HasTagFilters || !string.IsNullOrWhiteSpace(SearchText);
            TotalText = hasQuery ? $"筛选出 {Books.Count} 本 · 全库 {total} 本" : $"共 {total} 本";
            ShowEmptyState = total == 0;
            ShowNoResults = !ShowEmptyState && Books.Count == 0;

            // 文件名标签筛选选项（全库统计，不受当前筛选影响）
            var tagOptions = await _repository.GetTagOptionsAsync().ConfigureAwait(true);
            RebuildOptions(LanguageOptions, tagOptions.Languages, TagDimension.Language);
            RebuildOptions(LayoutOptions, tagOptions.Layouts, TagDimension.Layout);
            RebuildOptions(ContentOptions, tagOptions.Contents, TagDimension.Content);
            RebuildOptions(RatingOptions, tagOptions.Ratings, TagDimension.Rating);
            TagOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            ImportResult = $"加载书库失败：{ex.Message}";
            IsImportResultOpen = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSearchTextChanged(string? value) => _ = LoadAsync();

    partial void OnSortIndexChanged(int value) => _ = LoadAsync();

    partial void OnTagLanguageFilterChanged(string? value) => OnTagFilterChanged();

    partial void OnTagLayoutFilterChanged(string? value) => OnTagFilterChanged();

    partial void OnTagContentFilterChanged(string? value) => OnTagFilterChanged();

    partial void OnTagRatingFilterChanged(string? value) => OnTagFilterChanged();

    private void OnTagFilterChanged()
    {
        HasTagFilters = TagLanguageFilter is not null || TagLayoutFilter is not null
            || TagContentFilter is not null || TagRatingFilter is not null;
        if (!_suppressFilterReload)
        {
            _ = LoadAsync();
        }
    }

    /// <summary>清除全部标签筛选并刷新。</summary>
    public void ClearTagFilters()
    {
        if (!HasTagFilters)
        {
            return;
        }

        _suppressFilterReload = true;
        try
        {
            TagLanguageFilter = null;
            TagLayoutFilter = null;
            TagContentFilter = null;
            TagRatingFilter = null;
        }
        finally
        {
            _suppressFilterReload = false;
        }

        _ = LoadAsync();
    }

    private static void RebuildOptions(
        ObservableCollection<TagFilterOption> target,
        IReadOnlyList<TagCount> counts,
        TagDimension dimension)
    {
        var ordered = counts
            .OrderBy(c => TagCatalog.OrderIndex(dimension, c.Key))
            .ThenBy(c => c.Key, StringComparer.Ordinal)
            .Select(c => new TagFilterOption(c.Key, $"{TagCatalog.DisplayName(c.Key)} ({c.Count})"))
            .ToList();

        target.Clear();
        target.Add(new TagFilterOption(null, "全部"));
        foreach (var option in ordered)
        {
            target.Add(option);
        }
    }

    /// <summary>选择文件夹并导入（需要窗口句柄驱动系统对话框）。</summary>
    public async Task ImportFolderAsync(IntPtr windowHandle)
    {
        var picker = new Windows.Storage.Pickers.FolderPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
        };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle);

        var folder = await picker.PickSingleFolderAsync();
        if (folder is null)
        {
            return;
        }

        await ImportPathAsync(folder.Path);
    }

    /// <summary>扫描导入指定文件夹。</summary>
    public async Task ImportPathAsync(string folderPath)
    {
        if (IsImporting)
        {
            return;
        }

        IsImporting = true;
        IsImportResultOpen = false;
        ImportStatus = "正在扫描文件夹…";

        var progress = new Progress<ScanProgress>(p =>
        {
            var file = p.CurrentFile is null ? "" : $" · {Path.GetFileName(p.CurrentFile)}";
            ImportStatus = $"发现 {p.Discovered} · 新增 {p.Imported} · 跳过 {p.Skipped}{file}";
        });

        try
        {
            var (_, result) = await Task
                .Run(() => _scanner.AddFolderSourceAsync(folderPath, name: null, progress))
                .ConfigureAwait(true);

            var errorPart = result.Errors.Count > 0
                ? $"；{result.Errors.Count} 个文件未能导入（{result.Errors[0]}）"
                : "";
            var updatePart = result.Updated > 0 ? $"，同步改名 {result.Updated} 本" : "";
            ImportResult = $"导入完成：新增 {result.Imported} 本{updatePart}，跳过 {result.Skipped} 本，共发现 {result.Discovered} 个文件{errorPart}";
            IsImportResultOpen = true;

            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ImportResult = $"导入失败：{ex.Message}";
            IsImportResultOpen = true;
        }
        finally
        {
            IsImporting = false;
            ImportStatus = "";
        }
    }

    public void OpenBook(BookItemViewModel item) => OpenBookRequested?.Invoke(this, item);

    /// <summary>切换收藏状态（书架卡片星标），失败时回滚。</summary>
    public async Task ToggleFavoriteAsync(BookItemViewModel item)
    {
        var newState = !item.Book.IsFavorite;
        item.Book.IsFavorite = newState;
        try
        {
            await _repository.UpdateBookAsync(item.Book).ConfigureAwait(true);
        }
        catch
        {
            item.Book.IsFavorite = !newState;
        }

        item.RaiseFavoriteChanged();
    }
}
