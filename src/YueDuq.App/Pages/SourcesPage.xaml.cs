using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YueDuq.App.ViewModels;

namespace YueDuq.App.Pages;

public sealed partial class SourcesPage : Page
{
    public SourcesViewModel ViewModel { get; }

    public SourcesPage()
    {
        ViewModel = App.GetService<SourcesViewModel>();
        InitializeComponent();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync();
    }

    private async void OnAddFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var window = App.Current.MainWindow;
            if (window is null)
            {
                return;
            }

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            await ViewModel.AddFolderAsync(hwnd);
        }
        catch (Exception ex)
        {
            Services.Diagnostics.Log("OnAddFolderClick 异常: " + ex);
        }
    }

    private async void OnRescanClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SourceItemViewModel item })
        {
            await ViewModel.RescanAsync(item);
        }
    }

    private async void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SourceItemViewModel item } || ViewModel.IsBusy)
        {
            return;
        }

        var hasBooks = item.BookCount > 0;
        var dialog = new ContentDialog
        {
            Title = $"移除「{item.Name}」",
            Content = hasBooks
                ? $"该内容源下有 {item.BookCount} 本书，请选择移除方式：\n\n" +
                  "\u2022 移除源和书籍：书籍同时从书架移除（磁盘文件不受影响）。\n" +
                  "\u2022 仅移除源：书籍保留在书架，之后不再随该源更新。"
                : "移除后不再扫描该文件夹。",
            PrimaryButtonText = hasBooks ? "移除源和书籍" : "移除",
            SecondaryButtonText = hasBooks ? "仅移除源" : "",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            await ViewModel.RemoveAsync(item, deleteBooks: hasBooks);
        }
        else if (result == ContentDialogResult.Secondary)
        {
            await ViewModel.RemoveAsync(item, deleteBooks: false);
        }
    }
}
