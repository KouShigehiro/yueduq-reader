using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using Windows.System;
using YueDuq.App.Services;
using YueDuq.Core.Abstractions;
using YueDuq.Core.Models;
using YueDuq.Data;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace YueDuq.App.ViewModels;

/// <summary>
/// 固定版式阅读器（PDF / 漫画）：页面渲染管线、LRU 缓存、前后页预取、
/// 翻页与缩放状态、进度节流落盘。
/// </summary>
public sealed partial class FixedLayoutReaderViewModel : ObservableObject
{
    /// <summary>渲染位图最长边（像素），兼顾清晰度与内存。</summary>
    private const int RenderEdge = 2200;

    /// <summary>位图缓存容量（当前页 + 前后各预取 2 页 + 缓冲）。</summary>
    private const int CacheCapacity = 8;

    /// <summary>前后预取半径。</summary>
    private const int PrefetchRadius = 2;

    private readonly LibraryRepository _repository;
    private readonly IBookParser _parser;
    private readonly ReaderSettingsStore _settingsStore;

    private readonly Dictionary<int, BitmapImage> _cache = [];
    private readonly LinkedList<int> _lru = new();
    private readonly SemaphoreSlim _renderGate = new(1, 1);

    private DispatcherQueue? _dispatcher;
    private DispatcherQueueTimer? _saveTimer;
    private IFixedLayoutBook? _document;
    private Book? _book;
    private float _zoom = 1f;
    private int _navVersion;

    public FixedLayoutReaderViewModel(
        LibraryRepository repository,
        IBookParser parser,
        ReaderSettingsStore settingsStore)
    {
        _repository = repository;
        _parser = parser;
        _settingsStore = settingsStore;
    }

    // ---------- 可绑定状态 ----------

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial string BookTitle { get; set; } = "";

    [ObservableProperty]
    public partial BitmapImage? CurrentImage { get; set; }

    [ObservableProperty]
    public partial int CurrentIndex { get; set; }

    [ObservableProperty]
    public partial int PageCount { get; set; }

    /// <summary>漫画右到左翻页（日漫）。</summary>
    [ObservableProperty]
    public partial bool IsRtl { get; set; }

    [ObservableProperty]
    public partial PageFitMode FitMode { get; set; } = PageFitMode.FitPage;

    [ObservableProperty]
    public partial PageTurnMode TurnMode { get; set; } = PageTurnMode.Horizontal;

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    /// <summary>打开时恢复的缩放（由视图在首次布局后应用）。</summary>
    [ObservableProperty]
    public partial double InitialZoom { get; set; } = 1;

    public string PageText => PageCount == 0 ? "" : $"{CurrentIndex + 1} / {PageCount}";

    /// <summary>当前缩放下限 / 上限（与 ScrollViewer 保持一致）。</summary>
    public float MinZoom => 0.5f;

    public float MaxZoom => 4f;

    // ---------- 打开 / 关闭 ----------

    /// <summary>打开一本书；成功返回 null，失败返回错误信息（不抛异常）。</summary>
    public async Task<string?> OpenAsync(int bookId)
    {
        ErrorMessage = null;
        try
        {
            await CloseAsync().ConfigureAwait(true);

            _dispatcher = DispatcherQueue.GetForCurrentThread();
            _saveTimer = _dispatcher.CreateTimer();
            _saveTimer.Interval = TimeSpan.FromMilliseconds(700);
            _saveTimer.IsRepeating = false;
            _saveTimer.Tick += async (_, _) => await SaveProgressAsync();

            var book = await _repository.GetBookAsync(bookId).ConfigureAwait(true);
            if (book is null || !book.IsFixedLayout)
            {
                ErrorMessage = "找不到这本书，或格式不支持固定版式阅读。";
                return ErrorMessage;
            }

            var document = await _parser.OpenAsync(book.FilePath, book.Format).ConfigureAwait(true);
            if (document is not IFixedLayoutBook fixedBook || fixedBook.PageCount <= 0)
            {
                document.Dispose();
                ErrorMessage = "无法解析这本书的内容。";
                return ErrorMessage;
            }

            _book = book;
            _document = fixedBook;
            PageCount = fixedBook.PageCount;
            BookTitle = book.Title;
            IsRtl = book.RtlComic;
            FitMode = _settingsStore.Current.FitMode;
            TurnMode = _settingsStore.Current.TurnMode;
            _zoom = 1f;

            // 恢复上次阅读位置与缩放
            var progress = await _repository.GetProgressAsync(bookId).ConfigureAwait(true);
            if (progress is not null && progress.Zoom is >= 0.5f and <= 4f)
            {
                _zoom = progress.Zoom;
            }

            var startIndex = Math.Clamp(progress?.PageIndex ?? 0, 0, PageCount - 1);
            InitialZoom = _zoom;
            CurrentIndex = -1; // 强制走一次页面加载
            await GoToAsync(startIndex).ConfigureAwait(true);
            if (CurrentIndex != startIndex)
            {
                // 打开期间视图尚不可见，用户不可能操作；出现异常导航则回退到目标页
                await GoToAsync(startIndex).ConfigureAwait(true);
            }

            await _repository.TouchBookOpenedAsync(bookId).ConfigureAwait(true);

            IsOpen = true;
            return null;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"打开失败：{ex.Message}";
            return ErrorMessage;
        }
    }

    /// <summary>关闭阅读器：立即落盘进度并释放文档。</summary>
    public async Task CloseAsync()
    {
        _saveTimer?.Stop();

        if (_book is not null)
        {
            try
            {
                await SaveProgressAsync().ConfigureAwait(true);
            }
            catch
            {
                // 进度写入失败不阻塞关闭
            }
        }

        _document?.Dispose();
        _document = null;
        _book = null;
        _cache.Clear();
        _lru.Clear();
        CurrentImage = null;
        IsOpen = false;
        _navVersion++;
    }

    // ---------- 翻页 ----------

    public Task NextAsync() => GoToAsync(CurrentIndex + 1, forward: true);

    public Task PrevAsync() => GoToAsync(CurrentIndex - 1, forward: false);

    public async Task GoToAsync(int index, bool forward = true)
    {
        if (_document is null || PageCount == 0)
        {
            return;
        }

        index = Math.Clamp(index, 0, PageCount - 1);
        var version = ++_navVersion;

        IsLoading = !_cache.ContainsKey(index);
        var bitmap = await LoadPageAsync(index).ConfigureAwait(true);
        if (bitmap is null || version != _navVersion)
        {
            return;
        }

        CurrentIndex = index;
        CurrentImage = bitmap;
        IsLoading = false;
        ScheduleProgressSave();
        _ = PrefetchAsync(index, forward);
    }

    public Task GoToFirstAsync() => GoToAsync(0, forward: false);

    public Task GoToLastAsync() => GoToAsync(PageCount - 1);

    /// <summary>判断某个按键是否触发下一页（含方向键智能映射与自定义键）。</summary>
    public bool IsNextKey(VirtualKey key)
    {
        var settings = _settingsStore.Current;
        if (key == VirtualKey.Space || IsCustomKey(key, settings.NextKey))
        {
            return true;
        }

        return TurnMode == PageTurnMode.Vertical
            ? key == VirtualKey.Down
            : IsRtl ? key == VirtualKey.Left : key == VirtualKey.Right;
    }

    /// <summary>判断某个按键是否触发上一页。</summary>
    public bool IsPrevKey(VirtualKey key)
    {
        var settings = _settingsStore.Current;
        if (IsCustomKey(key, settings.PrevKey))
        {
            return true;
        }

        return TurnMode == PageTurnMode.Vertical
            ? key == VirtualKey.Up
            : IsRtl ? key == VirtualKey.Right : key == VirtualKey.Left;
    }

    private static bool IsCustomKey(VirtualKey key, string bound)
        => !string.IsNullOrEmpty(bound) && key.ToString().Equals(bound, StringComparison.OrdinalIgnoreCase);

    // ---------- 适配 / 方向 / 缩放 ----------

    partial void OnFitModeChanged(PageFitMode value)
    {
        _settingsStore.Current.FitMode = value;
        _settingsStore.Save();
    }

    partial void OnTurnModeChanged(PageTurnMode value)
    {
        _settingsStore.Current.TurnMode = value;
        _settingsStore.Save();
    }

    partial void OnCurrentIndexChanged(int value) => OnPropertyChanged(nameof(PageText));

    partial void OnPageCountChanged(int value) => OnPropertyChanged(nameof(PageText));

    /// <summary>切换漫画右到左翻页并持久化到书籍记录。</summary>
    public async Task ToggleRtlAsync()
    {
        IsRtl = !IsRtl;
        if (_book is not null)
        {
            _book.RtlComic = IsRtl;
            try
            {
                await _repository.UpdateBookAsync(_book).ConfigureAwait(true);
            }
            catch
            {
                // 持久化失败不阻塞阅读
            }
        }
    }

    /// <summary>由视图汇报当前缩放（用于进度保存与显示）。</summary>
    public void NotifyZoomChanged(float zoom)
    {
        _zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        ScheduleProgressSave();
    }

    // ---------- 页面渲染与缓存 ----------

    private async Task<BitmapImage?> LoadPageAsync(int index)
    {
        if (_document is null || index < 0 || index >= PageCount)
        {
            return null;
        }

        if (_cache.TryGetValue(index, out var cached))
        {
            TouchLru(index);
            return cached;
        }

        // 串行渲染：同一文档并发渲染不安全，且避免同页重复渲染
        await _renderGate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (_cache.TryGetValue(index, out cached))
            {
                TouchLru(index);
                return cached;
            }

            var bytes = await _document
                .RenderPageAsync(index, PageRenderOptions.Fit(RenderEdge))
                .ConfigureAwait(true);
            var bitmap = await CreateBitmapAsync(bytes).ConfigureAwait(true);
            AddToCache(index, bitmap);
            return bitmap;
        }
        finally
        {
            _renderGate.Release();
        }
    }

    /// <summary>按距离由近及远预取前后页；失败静默。</summary>
    private async Task PrefetchAsync(int center, bool forward)
    {
        for (var offset = 1; offset <= PrefetchRadius; offset++)
        {
            var order = forward ? new[] { center + offset, center - offset } : new[] { center - offset, center + offset };
            foreach (var index in order)
            {
                if (index < 0 || index >= PageCount || _cache.ContainsKey(index))
                {
                    continue;
                }

                try
                {
                    await LoadPageAsync(index).ConfigureAwait(true);
                }
                catch
                {
                    // 预取失败不影响阅读
                }
            }
        }
    }

    private void AddToCache(int index, BitmapImage bitmap)
    {
        if (!_cache.TryAdd(index, bitmap))
        {
            return;
        }

        _lru.AddFirst(index);
        while (_cache.Count > CacheCapacity)
        {
            var oldest = _lru.Last!.Value;
            _lru.RemoveLast();
            _cache.Remove(oldest);
        }
    }

    private void TouchLru(int index)
    {
        _lru.Remove(index);
        _lru.AddFirst(index);
    }

    private static async Task<BitmapImage> CreateBitmapAsync(byte[] bytes)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            writer.DetachStream();
        }

        stream.Seek(0);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }

    // ---------- 进度 ----------

    private void ScheduleProgressSave()
    {
        _saveTimer?.Stop();
        _saveTimer?.Start();
    }

    private async Task SaveProgressAsync()
    {
        if (_book is null || PageCount == 0)
        {
            return;
        }

        try
        {
            var progress = new ReadingProgress
            {
                BookId = _book.Id,
                ChapterIndex = 0,
                PageIndex = CurrentIndex,
                OffsetRatio = 0,
                Percent = (CurrentIndex + 1.0) / PageCount,
                LocationText = $"第 {CurrentIndex + 1} 页 / 共 {PageCount} 页",
                Zoom = _zoom,
                UpdatedAt = DateTime.Now,
            };
            await _repository.UpsertProgressAsync(progress).ConfigureAwait(true);
        }
        catch
        {
            // 进度写入失败不影响阅读
        }
    }
}
