using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using YueDuq.App.Services;
using YueDuq.App.ViewModels;
using YueDuq.Core.Abstractions;
using YueDuq.Core.Utils;
using YueDuq.Data;
using YueDuq.Formats;
using YueDuq.Sources;

namespace YueDuq.App;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Diagnostics.Log("UnhandledException: " + e.Exception);
        };
    }

    /// <summary>当前应用实例（便于页面获取服务与主窗口）。</summary>
    public static new App Current => (App)Application.Current;

    public IServiceProvider Services { get; private set; } = null!;

    public Window? MainWindow => _window;

    public static T GetService<T>() where T : notnull
        => Current.Services.GetRequiredService<T>();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 单实例：已有实例在运行时，把本次激活重定向给它，然后退出当前进程，
        // 由主实例展开并前置已有窗口（避免重复双击开出多个窗口）。
        var mainInstance = AppInstance.FindOrRegisterForKey("Books.MainInstance");
        if (!mainInstance.IsCurrent)
        {
            await mainInstance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            Process.GetCurrentProcess().Kill();
            return;
        }

        // 主实例：收到后续启动的激活请求时，还原并前置主窗口。
        mainInstance.Activated += OnInstanceActivated;

        AppPaths.EnsureCreated();
        Services = ConfigureServices();

        try
        {
            await Services.GetRequiredService<LibraryRepository>()
                .InitializeAsync()
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            LogStartupError(ex);
        }

        _window = new MainWindow();
        _window.Activate();
    }

    /// <summary>非主实例启动被重定向到这里：展开（若最小化）并前置主窗口。</summary>
    private void OnInstanceActivated(object? sender, AppActivationArguments args)
    {
        _window?.DispatcherQueue.TryEnqueue(() =>
        {
            if (_window is null)
            {
                return;
            }

            if (_window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            {
                presenter.Restore();
            }

            _window.Activate();
        });
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddDbContextFactory<LibraryDbContext>(options =>
            options.UseSqlite($"Data Source={AppPaths.DatabasePath}"));

        services.AddSingleton<LibraryRepository>();
        services.AddSingleton<IBookParser, BookParserService>();
        services.AddSingleton<LibraryScanner>();
        services.AddSingleton<ReaderSettingsStore>();
        services.AddSingleton<BookshelfViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<SourcesViewModel>();
        services.AddSingleton<FixedLayoutReaderViewModel>();

        return services.BuildServiceProvider();
    }

    private static void LogStartupError(Exception ex)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(AppPaths.Root, "startup.log"),
                $"[{DateTime.Now:O}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // 忽略日志写入失败
        }
    }
}
