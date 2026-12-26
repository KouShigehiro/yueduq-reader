using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YueDuq.App.ViewModels;
using YueDuq.Core.Models;

namespace YueDuq.App.Pages;

public sealed partial class BookshelfPage : Page
{
    public BookshelfViewModel ViewModel { get; }

    private bool _syncingTagFilters;

    public BookshelfPage()
    {
        ViewModel = App.GetService<BookshelfViewModel>();
        InitializeComponent();
        ViewModel.OpenBookRequested += OnOpenBookRequested;
        ViewModel.TagOptionsChanged += OnTagOptionsChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync();
        SyncTagFilters();
    }

    // ---------- 文件名标签筛选 ----------

    private void OnTagOptionsChanged(object? sender, EventArgs e) => SyncTagFilters();

    /// <summary>把 ViewModel 中的筛选选项与当前选中值同步到四个下拉框。</summary>
    private void SyncTagFilters()
    {
        _syncingTagFilters = true;
        try
        {
            FillFilter(LangFilter, ViewModel.LanguageOptions, ViewModel.TagLanguageFilter);
            FillFilter(LayoutFilter, ViewModel.LayoutOptions, ViewModel.TagLayoutFilter);
            FillFilter(ContentFilter, ViewModel.ContentOptions, ViewModel.TagContentFilter);
            FillFilter(RatingFilter, ViewModel.RatingOptions, ViewModel.TagRatingFilter);
            UpdateClearFilterButton();
        }
        finally
        {
            _syncingTagFilters = false;
        }
    }

    private static void FillFilter(ComboBox box, IReadOnlyList<TagFilterOption> options, string? selectedKey)
    {
        box.ItemsSource = options;
        var index = 0;
        if (selectedKey is not null)
        {
            for (var i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Key, selectedKey, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }
        }

        box.SelectedIndex = index;
    }

    private void OnTagFilterSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 选项重建时 SelectedItem 会短暂为空，忽略这类中间状态
        if (_syncingTagFilters || sender is ComboBox { SelectedItem: null })
        {
            return;
        }

        ViewModel.TagLanguageFilter = (LangFilter.SelectedItem as TagFilterOption)?.Key;
        ViewModel.TagLayoutFilter = (LayoutFilter.SelectedItem as TagFilterOption)?.Key;
        ViewModel.TagContentFilter = (ContentFilter.SelectedItem as TagFilterOption)?.Key;
        ViewModel.TagRatingFilter = (RatingFilter.SelectedItem as TagFilterOption)?.Key;
        UpdateClearFilterButton();
    }

    private void OnClearFiltersClick(object sender, RoutedEventArgs e) => ViewModel.ClearTagFilters();

    private void UpdateClearFilterButton()
        => ClearFilterButton.Visibility = ViewModel.HasTagFilters ? Visibility.Visible : Visibility.Collapsed;

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        var window = App.Current.MainWindow;
        if (window is null)
        {
            return;
        }

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        await ViewModel.ImportFolderAsync(hwnd);
    }

    private void OnBookItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BookItemViewModel item)
        {
            ViewModel.OpenBook(item);
        }
    }

    private async void OnToggleFavoriteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is BookItemViewModel item)
        {
            await ViewModel.ToggleFavoriteAsync(item);
        }
    }

    /// <summary>供阅读器关闭后刷新书架进度。</summary>
    public Task RefreshAsync() => ViewModel.LoadAsync();

    private async void OnOpenBookRequested(object? sender, BookItemViewModel item)
    {
        if (item.Book.IsReflowable)
        {
            ReaderInfoBar.Title = item.Title;
            ReaderInfoBar.Message = $"{item.Book.Format.DisplayName()} 阅读器将在下一里程碑提供（M3）。";
            ReaderInfoBar.IsOpen = true;
            return;
        }

        if (App.Current.MainWindow is MainWindow window)
        {
            var error = await window.OpenReaderAsync(item.Book.Id);
            if (error is not null)
            {
                ReaderInfoBar.Title = "无法打开";
                ReaderInfoBar.Message = error;
                ReaderInfoBar.IsOpen = true;
            }
        }
    }
}
