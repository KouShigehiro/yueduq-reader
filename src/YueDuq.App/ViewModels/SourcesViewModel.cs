using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using YueDuq.App.Services;
using YueDuq.Core.Abstractions;
using YueDuq.Data;
using YueDuq.Sources;

namespace YueDuq.App.ViewModels;

/// <summary>内容源页视图模型：源列表、添加文件夹、重新扫描、移除源。</summary>
public sealed partial class SourcesViewModel(LibraryRepository repository, LibraryScanner scanner) : ObservableObject
{
    private readonly LibraryRepository _repository = repository;
    private readonly LibraryScanner _scanner = scanner;

    public ObservableCollection<SourceItemViewModel> Sources { get; } = [];

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool HasSources { get; set; }

    /// <summary>标题下方摘要（如“2 个内容源 · 共 340 本”）。</summary>
    [ObservableProperty]
    public partial string? SummaryText { get; set; }

    /// <summary>添加 / 扫描 / 移除进行中（期间禁用操作按钮）。</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? StatusText { get; set; }

    [ObservableProperty]
    public partial bool IsStatusOpen { get; set; }

    [ObservableProperty]
    public partial bool IsStatusError { get; set; }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var sources = await _repository.GetSourcesAsync().ConfigureAwait(true);

            Sources.Clear();
            foreach (var source in sources)
            {
                var count = await _repository.CountBooksInSourceAsync(source.Id).ConfigureAwait(true);
                Sources.Add(new SourceItemViewModel(source, count));
            }

            HasSources = Sources.Count > 0;
            var totalBooks = Sources.Sum(s => s.BookCount);
            SummaryText = HasSources ? $"{Sources.Count} 个内容源 · 共 {totalBooks} 本" : "还没有内容源";
        }
        catch (Exception ex)
        {
            ShowStatus($"加载内容源失败：{ex.Message}", isError: true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>选择文件夹并添加为内容源（随即扫描导入）。</summary>
    public async Task AddFolderAsync(IntPtr windowHandle)
    {
        if (IsBusy)
        {
            return;
        }

        Diagnostics.Log("AddFolder: 创建 FolderPicker");
        Windows.Storage.StorageFolder? folder;
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle);

            folder = await picker.PickSingleFolderAsync();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("AddFolder: picker 异常 " + ex);
            ShowStatus($"打开文件夹选择器失败：{ex.Message}", isError: true);
            return;
        }

        // 在 UI 线程取出路径字符串，避免后台线程访问 WinRT 对象
        string? folderPath = null;
        try
        {
            folderPath = folder?.Path;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("AddFolder: 读取文件夹路径异常 " + ex);
        }

        Diagnostics.Log($"AddFolder: picker 返回 path={folderPath ?? "(null)"}");
        if (string.IsNullOrEmpty(folderPath))
        {
            return;
        }

        IsBusy = true;
        IsStatusError = false;
        IsStatusOpen = true;
        StatusText = $"正在扫描 {folderPath} …";

        var progress = CreateProgress();

        try
        {
            var (_, result) = await Task
                .Run(() => _scanner.AddFolderSourceAsync(folderPath, name: null, progress))
                .ConfigureAwait(true);

            ShowStatus(FormatResult("扫描完成", result), result.Errors.Count > 0);
            await LoadAsync().ConfigureAwait(true);
            Diagnostics.Log(
                $"AddFolder: 完成 discovered={result.Discovered} imported={result.Imported} skipped={result.Skipped}");
        }
        catch (Exception ex)
        {
            Diagnostics.Log("AddFolder: 扫描异常 " + ex);
            ShowStatus($"添加失败：{ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>重新扫描单个内容源。</summary>
    public async Task RescanAsync(SourceItemViewModel item)
    {
        if (IsBusy || item is null)
        {
            return;
        }

        IsBusy = true;
        IsStatusError = false;
        IsStatusOpen = true;
        StatusText = $"正在扫描「{item.Name}」…";

        var progress = CreateProgress();

        try
        {
            var result = await Task
                .Run(() => _scanner.ScanSourceAsync(item.Source, progress))
                .ConfigureAwait(true);

            ShowStatus(FormatResult($"「{item.Name}」扫描完成", result), result.Errors.Count > 0);
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowStatus($"扫描失败：{ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>移除内容源；deleteBooks 为 true 时同时从书架移除其下书籍。</summary>
    public async Task RemoveAsync(SourceItemViewModel item, bool deleteBooks)
    {
        if (IsBusy || item is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _repository.RemoveSourceAsync(item.Source.Id, deleteBooks).ConfigureAwait(true);
            ShowStatus(deleteBooks
                ? $"已移除「{item.Name}」及其 {item.BookCount} 本书。"
                : $"已移除「{item.Name}」，书籍保留在书架。");

            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowStatus($"移除失败：{ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Progress<ScanProgress> CreateProgress() => new(p =>
    {
        var file = p.CurrentFile is null ? "" : $" · {Path.GetFileName(p.CurrentFile)}";
        StatusText = $"发现 {p.Discovered} · 新增 {p.Imported} · 跳过 {p.Skipped}{file}";
    });

    private static string FormatResult(string prefix, ScanResult result)
    {
        var errorPart = result.Errors.Count > 0
            ? $"；{result.Errors.Count} 个文件未能导入（{result.Errors[0]}）"
            : "";
        var updatePart = result.Updated > 0 ? $"，同步改名 {result.Updated} 本" : "";
        return $"{prefix}：新增 {result.Imported} 本{updatePart}，跳过 {result.Skipped} 本，共发现 {result.Discovered} 个文件{errorPart}";
    }

    private void ShowStatus(string text, bool isError = false)
    {
        StatusText = text;
        IsStatusError = isError;
        IsStatusOpen = true;
    }
}
