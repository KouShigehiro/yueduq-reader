using System.ComponentModel;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using YueDuq.App.Services;
using YueDuq.App.ViewModels;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace YueDuq.App.Views;

/// <summary>
/// 固定版式阅读器视图：单击翻页（左右 / 上下区域随翻页方向切换）、
/// 方向键 / 自定义键翻页、滚轮滚动与边缘翻页、双击与 Ctrl + 滚轮缩放。
/// </summary>
public sealed partial class FixedLayoutReaderView : UserControl
{
    private const int DoubleTapWindowMs = 280;
    private const double DoubleTapSlopPx = 16;
    private const int ClickDelayMs = 270;
    private const int WheelTurnDebounceMs = 350;

    private readonly List<DispatcherQueueTimer> _pendingClicks = [];
    private long _lastTapTime;
    private Point _lastTapPos;
    private long _lastWheelTurn;

    // 初始为 true：吞掉滑块模板应用时的初始 coercion 事件（0→1），
    // 首次 SyncSlider 后恢复为用户可交互状态
    private bool _syncingSlider = true;
    private bool _zoomApplied;

    public FixedLayoutReaderViewModel ViewModel { get; }

    /// <summary>阅读器请求关闭（返回按钮 / Esc）。</summary>
    public event EventHandler? CloseRequested;

    public FixedLayoutReaderView()
    {
        ViewModel = App.GetService<FixedLayoutReaderViewModel>();
        InitializeComponent();

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnRootKeyDown), true);
        Scroll.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnWheel), true);
        Scroll.SizeChanged += OnScrollSizeChanged;
        Scroll.ViewChanged += OnScrollViewChanged;
    }

    /// <summary>打开书籍；成功返回 null，失败返回错误信息。</summary>
    public async Task<string?> OpenAsync(int bookId)
    {
        _zoomApplied = false;
        CancelPendingClicks();

        var error = await ViewModel.OpenAsync(bookId);
        if (error is null)
        {
            SyncControls();
            Focus(FocusState.Programmatic);
        }

        return error;
    }

    /// <summary>关闭阅读器（落盘进度后触发 CloseRequested）。</summary>
    public async Task RequestCloseAsync()
    {
        CancelPendingClicks();
        await ViewModel.CloseAsync();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    // ---------- 状态同步 ----------

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ViewModel.CurrentImage):
                PageImage.Source = ViewModel.CurrentImage;
                ApplyFit(resetScroll: true);
                break;
            case nameof(ViewModel.FitMode):
                SyncFitMenu();
                // 切换适配模式时重置缩放，避免残留缩放导致"整页"仍只显示局部
                Scroll.ChangeView(null, null, 1f, true);
                ApplyFit(resetScroll: true);
                break;
            case nameof(ViewModel.TurnMode):
                SyncTurnMenu();
                break;
            case nameof(ViewModel.IsRtl):
                RtlToggle.IsChecked = ViewModel.IsRtl;
                break;
            case nameof(ViewModel.CurrentIndex):
            case nameof(ViewModel.PageCount):
                SyncSlider();
                break;
        }
    }

    private void SyncControls()
    {
        PageImage.Source = ViewModel.CurrentImage;
        SyncTurnMenu();
        SyncFitMenu();
        SyncSlider();
        RtlToggle.IsChecked = ViewModel.IsRtl;
        ZoomText.Text = $"{ViewModel.InitialZoom * 100:F0}%";
        ApplyFit(resetScroll: true);
    }

    private void SyncTurnMenu()
    {
        TurnButton.Content = ViewModel.TurnMode == PageTurnMode.Vertical ? "上下" : "左右";
        TurnHorizontalItem.IsChecked = ViewModel.TurnMode == PageTurnMode.Horizontal;
        TurnVerticalItem.IsChecked = ViewModel.TurnMode == PageTurnMode.Vertical;
    }

    private void SyncFitMenu()
    {
        FitButton.Content = ViewModel.FitMode switch
        {
            PageFitMode.FitWidth => "宽度",
            PageFitMode.FitHeight => "高度",
            _ => "整页",
        };
        FitWidthItem.IsChecked = ViewModel.FitMode == PageFitMode.FitWidth;
        FitHeightItem.IsChecked = ViewModel.FitMode == PageFitMode.FitHeight;
        FitPageItem.IsChecked = ViewModel.FitMode == PageFitMode.FitPage;
    }

    private void SyncSlider()
    {
        _syncingSlider = true;
        PageSlider.Maximum = Math.Max(1, ViewModel.PageCount);
        PageSlider.Value = Math.Clamp(ViewModel.CurrentIndex + 1, 1, PageSlider.Maximum);
        _syncingSlider = false;
    }

    // ---------- 图像适配 ----------

    private void OnScrollSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_zoomApplied && ViewModel.IsOpen)
        {
            _zoomApplied = true;
            Scroll.ChangeView(
                null,
                null,
                (float)Math.Clamp(ViewModel.InitialZoom, ViewModel.MinZoom, ViewModel.MaxZoom),
                true);
        }

        ApplyFit(resetScroll: false);
    }

    private void OnScrollViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        ZoomText.Text = $"{Scroll.ZoomFactor * 100:F0}%";
        if (ViewModel.IsOpen)
        {
            ViewModel.NotifyZoomChanged(Scroll.ZoomFactor);
        }
    }

    /// <summary>按当前适配模式计算图片尺寸：对齐宽度 / 对齐高度 / 整页（两者兼顾）。</summary>
    private void ApplyFit(bool resetScroll)
    {
        if (PageImage.Source is not BitmapImage bitmap || bitmap.PixelWidth <= 0 || bitmap.PixelHeight <= 0)
        {
            return;
        }

        var viewportWidth = Scroll.ViewportWidth;
        var viewportHeight = Scroll.ViewportHeight;
        if (viewportWidth <= 1 || viewportHeight <= 1)
        {
            return; // 布局尚未就绪，SizeChanged 会再次触发
        }

        double imageWidth = bitmap.PixelWidth;
        double imageHeight = bitmap.PixelHeight;
        double width;
        double height;

        switch (ViewModel.FitMode)
        {
            case PageFitMode.FitWidth:
                width = viewportWidth;
                height = imageHeight * viewportWidth / imageWidth;
                break;
            case PageFitMode.FitHeight:
                height = viewportHeight;
                width = imageWidth * viewportHeight / imageHeight;
                break;
            default:
                var scale = Math.Min(viewportWidth / imageWidth, viewportHeight / imageHeight);
                width = imageWidth * scale;
                height = imageHeight * scale;
                break;
        }

        PageImage.Width = Math.Max(1, width);
        PageImage.Height = Math.Max(1, height);

        if (resetScroll)
        {
            DispatcherQueue.TryEnqueue(() => Scroll.ChangeView(0, 0, null, true));
        }
    }

    // ---------- 单击 / 双击 ----------

    private void OnViewportTapped(object sender, TappedRoutedEventArgs e)
    {
        if (!ViewModel.IsOpen)
        {
            return;
        }

        var position = e.GetPosition(Viewport);
        var now = Environment.TickCount64;

        // 自定义双击判定：窗口短于系统阈值，快速连点不同区域仍可连续翻页
        var isDouble = _lastTapTime != 0
            && now - _lastTapTime < DoubleTapWindowMs
            && Math.Abs(position.X - _lastTapPos.X) < DoubleTapSlopPx
            && Math.Abs(position.Y - _lastTapPos.Y) < DoubleTapSlopPx;

        if (isDouble)
        {
            _lastTapTime = 0;
            CancelPendingClicks();
            ToggleZoom();
            return;
        }

        _lastTapTime = now;
        _lastTapPos = position;

        var action = ResolveTapAction(position);
        if (action is null)
        {
            return;
        }

        // 延迟执行以等待可能的双击（避免单击翻页与双击缩放冲突）
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(ClickDelayMs);
        timer.IsRepeating = false;
        timer.Tick += (t, _) =>
        {
            t.Stop();
            _pendingClicks.Remove(t);
            action();
        };
        _pendingClicks.Add(timer);
        timer.Start();
    }

    /// <summary>双击缩放：WinUI 对同位置第二次点击只派发 DoubleTapped（不再派发 Tapped），
    /// 这里取消单击延迟动作并切换缩放。</summary>
    private void OnViewportDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!ViewModel.IsOpen)
        {
            return;
        }

        _lastTapTime = 0;
        CancelPendingClicks();
        e.Handled = true;
        ToggleZoom();
    }

    private Action? ResolveTapAction(Point position)
    {
        var width = Viewport.ActualWidth;
        var height = Viewport.ActualHeight;
        if (width < 3 || height < 3)
        {
            return null;
        }

        if (ViewModel.TurnMode == PageTurnMode.Vertical)
        {
            var third = height / 3;
            if (position.Y < third)
            {
                return () => _ = TurnPageAsync(forward: false);
            }

            if (position.Y > height - third)
            {
                return () => _ = TurnPageAsync(forward: true);
            }

            return ToggleBars;
        }

        var thirdWidth = width / 3;
        var rtl = ViewModel.IsRtl;
        if (position.X < thirdWidth)
        {
            return () => _ = TurnPageAsync(forward: rtl);
        }

        if (position.X > width - thirdWidth)
        {
            return () => _ = TurnPageAsync(forward: !rtl);
        }

        return ToggleBars;
    }

    private async Task TurnPageAsync(bool forward)
    {
        Focus(FocusState.Programmatic);
        if (forward)
        {
            await ViewModel.NextAsync();
        }
        else
        {
            await ViewModel.PrevAsync();
        }
    }

    private void ToggleBars()
    {
        var visible = TopBar.Visibility != Visibility.Visible;
        TopBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        BottomBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Focus(FocusState.Programmatic);
    }

    private void CancelPendingClicks()
    {
        foreach (var timer in _pendingClicks)
        {
            timer.Stop();
        }

        _pendingClicks.Clear();
    }

    // ---------- 缩放 ----------

    private void ToggleZoom()
    {
        var target = Scroll.ZoomFactor > 1.05f ? 1f : 2f;
        Scroll.ChangeView(null, null, target, false);
    }

    private void ResetZoom() => Scroll.ChangeView(null, null, 1f, false);

    private void OnZoomResetClick(object sender, RoutedEventArgs e) => ResetZoom();

    // ---------- 键盘 ----------

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!ViewModel.IsOpen)
        {
            return;
        }

        var key = e.Key;

        if (key == VirtualKey.Escape)
        {
            e.Handled = true;
            _ = RequestCloseAsync();
            return;
        }

        if (key == VirtualKey.Home)
        {
            e.Handled = true;
            _ = ViewModel.GoToFirstAsync();
            return;
        }

        if (key == VirtualKey.End)
        {
            e.Handled = true;
            _ = ViewModel.GoToLastAsync();
            return;
        }

        if (key == VirtualKey.Number0 && IsCtrlDown())
        {
            e.Handled = true;
            ResetZoom();
            return;
        }

        if (ViewModel.IsNextKey(key))
        {
            e.Handled = true;
            _ = TurnPageAsync(forward: true);
            return;
        }

        if (ViewModel.IsPrevKey(key))
        {
            e.Handled = true;
            _ = TurnPageAsync(forward: false);
        }
    }

    private static bool IsCtrlDown()
        => InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);

    // ---------- 滚轮 ----------

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        if (!ViewModel.IsOpen)
        {
            return;
        }

        if (IsCtrlDown())
        {
            return; // Ctrl + 滚轮交给 ScrollViewer 缩放
        }

        var delta = e.GetCurrentPoint(Scroll).Properties.MouseWheelDelta;
        if (delta == 0)
        {
            return;
        }

        // 翻页后吸收惯性滚轮的余波
        var now = Environment.TickCount64;
        if (now - _lastWheelTurn < WheelTurnDebounceMs)
        {
            return;
        }

        // Windows 方向：滚轮向上看更前的内容、向下看更后的内容（与 macOS 自然滚动相反）。
        // 当前方向仍有滚动余地时交给 ScrollViewer；到达边缘后转换为翻页，方向与键盘一致。
        var canScroll = delta > 0
            ? Scroll.VerticalOffset > 1
                || (Scroll.ScrollableHeight <= 1 && Scroll.HorizontalOffset > 1)
            : Scroll.VerticalOffset < Scroll.ScrollableHeight - 1
                || (Scroll.ScrollableHeight <= 1 && Scroll.HorizontalOffset < Scroll.ScrollableWidth - 1);

        if (canScroll)
        {
            return;
        }

        e.Handled = true;
        _lastWheelTurn = now;
        _ = TurnPageAsync(forward: delta < 0);
    }

    // ---------- 工具栏按钮 ----------

    private void OnBackClick(object sender, RoutedEventArgs e) => _ = RequestCloseAsync();

    private async void OnRtlClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.ToggleRtlAsync();
        RtlToggle.IsChecked = ViewModel.IsRtl;
        Focus(FocusState.Programmatic);
    }

    private void OnTurnModeMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioMenuFlyoutItem { Tag: string tag }
            && Enum.TryParse<PageTurnMode>(tag, out var mode))
        {
            ViewModel.TurnMode = mode;
        }
    }

    private void OnFitModeMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioMenuFlyoutItem { Tag: string tag }
            && Enum.TryParse<PageFitMode>(tag, out var mode))
        {
            ViewModel.FitMode = mode;
        }
    }

    private async void OnSliderValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncingSlider || !ViewModel.IsOpen)
        {
            return;
        }

        var target = (int)Math.Round(e.NewValue) - 1;
        if (target == ViewModel.CurrentIndex)
        {
            return;
        }

        Focus(FocusState.Programmatic);
        await ViewModel.GoToAsync(target);
    }
}
