using YueDuq.Core.Utils;

namespace YueDuq.App.Services;

/// <summary>轻量级诊断日志：写入 {数据根}/app-debug.log，供开发期排查崩溃与异常。</summary>
internal static class Diagnostics
{
    private static readonly object Gate = new();

    public static void Log(string message)
    {
        try
        {
            lock (Gate)
            {
                File.AppendAllText(
                    Path.Combine(AppPaths.Root, "app-debug.log"),
                    $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // 忽略日志写入失败
        }
    }
}
