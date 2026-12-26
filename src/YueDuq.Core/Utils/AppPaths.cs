namespace YueDuq.Core.Utils;

/// <summary>应用数据目录（支持 YUEDUQ_DATA_DIR 环境变量覆盖，便于测试）。</summary>
public static class AppPaths
{
    private static string? _overrideRoot;

    public static string Root
    {
        get
        {
            if (_overrideRoot is not null) return _overrideRoot;
            var env = Environment.GetEnvironmentVariable("YUEDUQ_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(env)) return env;
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Books");
        }
    }

    public static string DatabasePath => Path.Combine(Root, "library.db");

    public static string CoversDirectory => Path.Combine(Root, "covers");

    public static string PageCacheDirectory => Path.Combine(Root, "cache", "pages");

    public static string SettingsFilePath => Path.Combine(Root, "settings.json");

    public static void OverrideRoot(string root) => _overrideRoot = root;

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(CoversDirectory);
        Directory.CreateDirectory(PageCacheDirectory);
    }
}
