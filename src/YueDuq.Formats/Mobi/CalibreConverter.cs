using System.Diagnostics;
using YueDuq.Core.Utils;

namespace YueDuq.Formats.Mobi;

/// <summary>Calibre ebook-convert 兜底：把 KF8/AZW3/HUFF 等无法本地解析的格式转换为 EPUB。</summary>
public static class CalibreConverter
{
    /// <summary>在 PATH 与常见安装位置查找 ebook-convert.exe。</summary>
    public static string? FindEbookConvert()
    {
        var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim(), "ebook-convert.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
                // 忽略非法 PATH 项
            }
        }

        string[] common =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Calibre2", "ebook-convert.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Calibre2", "ebook-convert.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Calibre2", "ebook-convert.exe"),
        ];

        return common.FirstOrDefault(File.Exists);
    }

    /// <summary>尝试转换为 EPUB 并返回输出路径；Calibre 未安装或转换失败返回 null。结果按文件哈希缓存。</summary>
    public static async Task<string?> TryConvertToEpubAsync(string inputPath, CancellationToken ct = default)
    {
        var executable = FindEbookConvert();
        if (executable is null) return null;

        try
        {
            var hash = await FileHash.ComputeAsync(inputPath, ct).ConfigureAwait(false);
            var outputDirectory = Path.Combine(AppPaths.PageCacheDirectory, "converted");
            Directory.CreateDirectory(outputDirectory);
            var outputPath = Path.Combine(outputDirectory, hash + ".epub");

            if (File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
            {
                return outputPath;
            }

            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add(inputPath);
            startInfo.ArgumentList.Add(outputPath);

            using var process = Process.Start(startInfo);
            if (process is null) return null;

            await process.WaitForExitAsync(ct).ConfigureAwait(false);

            return process.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0
                ? outputPath
                : null;
        }
        catch
        {
            return null;
        }
    }
}
