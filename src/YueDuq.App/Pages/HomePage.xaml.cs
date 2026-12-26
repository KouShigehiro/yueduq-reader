using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YueDuq.App.ViewModels;
using YueDuq.Core.Models;

namespace YueDuq.App.Pages;

/// <summary>首页：继续阅读（最近在读）+ 喜爱的漫画。</summary>
public sealed partial class HomePage : Page
{
    public HomeViewModel ViewModel { get; }

    public HomePage()
    {
        ViewModel = App.GetService<HomeViewModel>();
        InitializeComponent();
        ViewModel.OpenBookRequested += OnOpenBookRequested;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await ViewModel.LoadAsync();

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

    /// <summary>供阅读器关闭后刷新首页进度。</summary>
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
