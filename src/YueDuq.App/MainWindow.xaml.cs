using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YueDuq.App.Pages;
using YueDuq.App.Views;

namespace YueDuq.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        try
        {
            SystemBackdrop = new MicaBackdrop();
        }
        catch
        {
            // 系统不支持 Mica 时保持默认背景
        }

        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Books.ico");
            if (File.Exists(iconPath))
            {
                AppWindow.SetIcon(iconPath);
            }
        }
        catch
        {
            // 图标设置失败不影响启动
        }

        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 820));

        Nav.SelectionChanged += OnNavSelectionChanged;
        Nav.SelectedItem = Nav.MenuItems[0];
        ReaderOverlay.CloseRequested += OnReaderCloseRequested;
    }

    /// <summary>打开全屏阅读器；成功返回 null，失败返回错误信息。</summary>
    public async Task<string?> OpenReaderAsync(int bookId)
    {
        var error = await ReaderOverlay.OpenAsync(bookId);
        if (error is null)
        {
            ReaderOverlay.Visibility = Visibility.Visible;
            Nav.Visibility = Visibility.Collapsed;
        }

        return error;
    }

    private async void OnReaderCloseRequested(object? sender, EventArgs e)
    {
        ReaderOverlay.Visibility = Visibility.Collapsed;
        Nav.Visibility = Visibility.Visible;

        switch (ContentFrame.Content)
        {
            case BookshelfPage shelf:
                await shelf.RefreshAsync();
                break;
            case HomePage home:
                await home.RefreshAsync();
                break;
        }
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            Navigate(tag);
        }
    }

    private void Navigate(string tag)
    {
        var pageType = tag switch
        {
            "home" => typeof(HomePage),
            "sources" => typeof(SourcesPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(BookshelfPage),
        };

        if (ContentFrame.CurrentSourcePageType != pageType)
        {
            ContentFrame.Navigate(pageType);
        }
    }
}
