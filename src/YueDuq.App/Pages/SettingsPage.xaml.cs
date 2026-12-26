using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using YueDuq.App.Services;
using YueDuq.Sources;

namespace YueDuq.App.Pages;

/// <summary>设置页：阅读偏好（翻页方向 / 图片适配）、翻页快捷键绑定与书库维护。</summary>
public sealed partial class SettingsPage : Page
{
    private enum RecordingTarget
    {
        None,
        Next,
        Prev,
    }

    private readonly ReaderSettingsStore _settings = App.GetService<ReaderSettingsStore>();
    private RecordingTarget _recording = RecordingTarget.None;
    private bool _initializing = true;

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnRootKeyDown), true);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var settings = _settings.Current;
        TurnModeRadio.SelectedIndex = settings.TurnMode == PageTurnMode.Vertical ? 1 : 0;
        FitModeRadio.SelectedIndex = settings.FitMode switch
        {
            PageFitMode.FitWidth => 0,
            PageFitMode.FitHeight => 1,
            _ => 2,
        };

        RefreshKeyButtons();
        _initializing = false;
    }

    // ---------- 阅读偏好 ----------

    private void OnTurnModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        _settings.Current.TurnMode = TurnModeRadio.SelectedIndex == 1
            ? PageTurnMode.Vertical
            : PageTurnMode.Horizontal;
        _settings.Save();
    }

    private void OnFitModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        _settings.Current.FitMode = FitModeRadio.SelectedIndex switch
        {
            0 => PageFitMode.FitWidth,
            1 => PageFitMode.FitHeight,
            _ => PageFitMode.FitPage,
        };
        _settings.Save();
    }

    // ---------- 快捷键录制 ----------

    private void OnRecordNextKeyClick(object sender, RoutedEventArgs e)
    {
        _recording = RecordingTarget.Next;
        RefreshKeyButtons();
    }

    private void OnRecordPrevKeyClick(object sender, RoutedEventArgs e)
    {
        _recording = RecordingTarget.Prev;
        RefreshKeyButtons();
    }

    private void OnResetKeysClick(object sender, RoutedEventArgs e)
    {
        _recording = RecordingTarget.None;
        var settings = _settings.Current;
        settings.NextKey = "PageDown";
        settings.PrevKey = "PageUp";
        _settings.Save();
        RefreshKeyButtons();
    }

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_recording == RecordingTarget.None)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key;

        if (key == VirtualKey.Escape)
        {
            _recording = RecordingTarget.None;
            RefreshKeyButtons();
            return;
        }

        // 忽略单独的修饰键 / 导航键
        if (key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu
            or VirtualKey.LeftWindows or VirtualKey.RightWindows or VirtualKey.Tab)
        {
            return;
        }

        var settings = _settings.Current;
        if (_recording == RecordingTarget.Next)
        {
            settings.NextKey = key.ToString();
        }
        else
        {
            settings.PrevKey = key.ToString();
        }

        _settings.Save();
        _recording = RecordingTarget.None;
        RefreshKeyButtons();
    }

    private void RefreshKeyButtons()
    {
        var settings = _settings.Current;
        NextKeyButton.Content = _recording == RecordingTarget.Next ? "请按键…" : DescribeKey(settings.NextKey);
        PrevKeyButton.Content = _recording == RecordingTarget.Prev ? "请按键…" : DescribeKey(settings.PrevKey);
        RecordingHint.Visibility = _recording == RecordingTarget.None
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private static string DescribeKey(string key) => string.IsNullOrEmpty(key) ? "（未设置）" : key;

    // ---------- 书库维护 ----------

    private async void OnRebuildTagsClick(object sender, RoutedEventArgs e)
    {
        var scanner = App.GetService<LibraryScanner>();
        RebuildTagsButton.IsEnabled = false;
        RebuildTagsRing.IsActive = true;
        RebuildTagsRing.Visibility = Visibility.Visible;
        RebuildTagsInfo.IsOpen = false;

        try
        {
            var updated = await Task.Run(() => scanner.RebuildFileTagsAsync());
            RebuildTagsInfo.Severity = InfoBarSeverity.Success;
            RebuildTagsInfo.Message = updated > 0
                ? $"识别完成：{updated} 本书的分类标签已更新，可在书架页按语言 / 版式 / 内容 / 分级筛选。"
                : "识别完成：没有新的分类标签变化。";
            RebuildTagsInfo.IsOpen = true;
        }
        catch (Exception ex)
        {
            RebuildTagsInfo.Severity = InfoBarSeverity.Error;
            RebuildTagsInfo.Message = $"识别失败：{ex.Message}";
            RebuildTagsInfo.IsOpen = true;
        }
        finally
        {
            RebuildTagsButton.IsEnabled = true;
            RebuildTagsRing.IsActive = false;
            RebuildTagsRing.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>更新书库：全量重新扫描所有内容源，同步新增与改名 / 移动的文件。</summary>
    private async void OnUpdateLibraryClick(object sender, RoutedEventArgs e)
    {
        var scanner = App.GetService<LibraryScanner>();
        UpdateLibraryButton.IsEnabled = false;
        UpdateLibraryRing.IsActive = true;
        UpdateLibraryRing.Visibility = Visibility.Visible;
        UpdateLibraryInfo.IsOpen = false;

        try
        {
            var result = await Task.Run(() => scanner.ScanAllAsync());

            var parts = new List<string> { $"新增 {result.Imported} 本" };
            if (result.Updated > 0)
            {
                parts.Add($"同步改名 {result.Updated} 本");
            }

            parts.Add($"跳过 {result.Skipped} 本");
            var message = $"更新完成：{string.Join("，", parts)}，共发现 {result.Discovered} 个文件。";
            if (result.Errors.Count > 0)
            {
                message += $"（{result.Errors.Count} 个文件未能处理：{result.Errors[0]}）";
            }

            UpdateLibraryInfo.Severity = result.Errors.Count > 0
                ? InfoBarSeverity.Warning
                : InfoBarSeverity.Success;
            UpdateLibraryInfo.Message = message;
        }
        catch (Exception ex)
        {
            UpdateLibraryInfo.Severity = InfoBarSeverity.Error;
            UpdateLibraryInfo.Message = $"更新失败：{ex.Message}";
        }
        finally
        {
            UpdateLibraryButton.IsEnabled = true;
            UpdateLibraryRing.IsActive = false;
            UpdateLibraryRing.Visibility = Visibility.Collapsed;
            UpdateLibraryInfo.IsOpen = true;
        }
    }
}
