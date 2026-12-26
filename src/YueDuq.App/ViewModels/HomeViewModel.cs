using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using YueDuq.Data;

namespace YueDuq.App.ViewModels;

/// <summary>首页视图模型：继续阅读（读过但未读完）+ 已阅读（已读完）+ 喜爱的漫画。</summary>
public sealed partial class HomeViewModel(LibraryRepository repository) : ObservableObject
{
    private readonly LibraryRepository _repository = repository;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool HasContinueBooks { get; set; }

    [ObservableProperty]
    public partial bool HasFinishedBooks { get; set; }

    [ObservableProperty]
    public partial bool HasFavoriteBooks { get; set; }

    public ObservableCollection<BookItemViewModel> ContinueBooks { get; } = [];

    public ObservableCollection<BookItemViewModel> FinishedBooks { get; } = [];

    public ObservableCollection<BookItemViewModel> FavoriteBooks { get; } = [];

    /// <summary>请求打开一本书（阅读器接口）。</summary>
    public event EventHandler<BookItemViewModel>? OpenBookRequested;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            // 三组数据相互独立，并行查询减少首页加载延迟
            var continueTask = _repository.GetRecentReadingAsync(12);
            var finishedTask = _repository.GetFinishedBooksAsync(12);
            var favoritesTask = _repository.GetFavoriteBooksAsync(24);

            await Task.WhenAll(continueTask, finishedTask, favoritesTask).ConfigureAwait(true);

            var continueBooks = await continueTask.ConfigureAwait(true);
            ContinueBooks.Clear();
            foreach (var item in continueBooks)
            {
                ContinueBooks.Add(new BookItemViewModel(item));
            }

            HasContinueBooks = ContinueBooks.Count > 0;

            var finished = await finishedTask.ConfigureAwait(true);
            FinishedBooks.Clear();
            foreach (var item in finished)
            {
                FinishedBooks.Add(new BookItemViewModel(item));
            }

            HasFinishedBooks = FinishedBooks.Count > 0;

            var favorites = await favoritesTask.ConfigureAwait(true);
            FavoriteBooks.Clear();
            foreach (var item in favorites)
            {
                FavoriteBooks.Add(new BookItemViewModel(item));
            }

            HasFavoriteBooks = FavoriteBooks.Count > 0;
        }
        catch
        {
            // 首页加载失败静默处理，下次进入重试
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void OpenBook(BookItemViewModel item) => OpenBookRequested?.Invoke(this, item);

    /// <summary>取消喜爱（首页星标）：从“喜爱”列表移除；失败时回滚。</summary>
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
            item.RaiseFavoriteChanged();
            return;
        }

        if (newState)
        {
            item.RaiseFavoriteChanged();
            return;
        }

        FavoriteBooks.Remove(item);
        HasFavoriteBooks = FavoriteBooks.Count > 0;
    }
}
