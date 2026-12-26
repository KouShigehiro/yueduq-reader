using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace YueDuq.App.Converters;

/// <summary>x:Bind 函数绑定使用的 UI 转换器。</summary>
public static class UiConverters
{
    /// <summary>封面文件路径 → BitmapImage（按显示尺寸解码，路径为空或文件不存在返回 null）。</summary>
    public static ImageSource? Cover(string? filePath) => Cover(filePath, 300);

    /// <summary>大图封面（继续阅读等较大卡片使用）。</summary>
    public static ImageSource? CoverLarge(string? filePath) => Cover(filePath, 420);

    private static ImageSource? Cover(string? filePath, int decodePixelWidth)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        try
        {
            var bitmap = new BitmapImage { DecodePixelWidth = decodePixelWidth };
            bitmap.UriSource = new Uri(filePath);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static bool Not(bool value) => !value;

    /// <summary>操作状态 → InfoBar 严重级别（错误为红色，其余为信息样式）。</summary>
    public static InfoBarSeverity Severity(bool isError)
        => isError ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
}
