using System.Text.Json;
using System.Text.Json.Serialization;
using YueDuq.Core.Utils;

namespace YueDuq.App.Services;

/// <summary>图片适配模式：对齐宽度 / 对齐高度 / 整页显示（两者兼顾）。</summary>
public enum PageFitMode
{
    FitWidth,
    FitHeight,
    FitPage,
}

/// <summary>翻页方向：左右（水平）/ 上下（垂直）。</summary>
public enum PageTurnMode
{
    Horizontal,
    Vertical,
}

/// <summary>阅读器偏好（持久化到 settings.json）。</summary>
public sealed class ReaderSettings
{
    /// <summary>默认图片适配模式。</summary>
    public PageFitMode FitMode { get; set; } = PageFitMode.FitPage;

    /// <summary>默认翻页方向。</summary>
    public PageTurnMode TurnMode { get; set; } = PageTurnMode.Horizontal;

    /// <summary>下一页的自定义按键（Windows.System.VirtualKey 名称）。</summary>
    public string NextKey { get; set; } = "PageDown";

    /// <summary>上一页的自定义按键（Windows.System.VirtualKey 名称）。</summary>
    public string PrevKey { get; set; } = "PageUp";
}

/// <summary>阅读偏好的读写（进程内缓存，写入即时落盘）。</summary>
public sealed class ReaderSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private ReaderSettings? _current;

    public ReaderSettings Current => _current ??= Load();

    /// <summary>把当前设置写回磁盘（失败静默，不影响阅读）。</summary>
    public void Save()
    {
        try
        {
            AppPaths.EnsureCreated();
            File.WriteAllText(
                AppPaths.SettingsFilePath,
                JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch
        {
            // 设置写入失败不影响阅读
        }
    }

    private static ReaderSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFilePath))
            {
                var json = File.ReadAllText(AppPaths.SettingsFilePath);
                var settings = JsonSerializer.Deserialize<ReaderSettings>(json, JsonOptions);
                if (settings is not null)
                {
                    return settings;
                }
            }
        }
        catch
        {
            // 配置损坏时回到默认值
        }

        return new ReaderSettings();
    }
}
