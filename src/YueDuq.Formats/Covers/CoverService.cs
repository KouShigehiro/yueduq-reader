using YueDuq.Core.Abstractions;
using YueDuq.Core.Utils;
using YueDuq.Formats.Rendering;

namespace YueDuq.Formats.Covers;

/// <summary>封面生成：提取内嵌封面或渲染首页，统一输出为限制尺寸的 JPEG 文件。</summary>
public static class CoverService
{
    public const int CoverMaxWidth = 600;
    public const int CoverMaxHeight = 900;

    private static int _coversDirectoryEnsured;

    /// <summary>
    /// 为文档生成封面文件（写入 AppPaths.CoversDirectory），返回文件绝对路径；失败返回 null。
    /// </summary>
    /// <param name="document">已打开的文档。</param>
    /// <param name="fileName">目标文件名（如 "&lt;hash&gt;.jpg"）。</param>
    public static async Task<string?> CreateCoverFileAsync(
        IBookDocument document,
        string fileName,
        CancellationToken ct = default)
    {
        try
        {
            byte[]? raw = await document.GetCoverAsync(ct).ConfigureAwait(false);

            // 无内嵌封面时，固定版式文档回退渲染首页
            if (raw is null && document is IFixedLayoutBook fixedLayout && fixedLayout.PageCount > 0)
            {
                raw = await fixedLayout
                    .RenderPageAsync(0, PageRenderOptions.Fit(900, 86), ct)
                    .ConfigureAwait(false);
            }

            if (raw is null || raw.Length == 0) return null;

            var jpeg = ImageRendering.NormalizeToJpeg(
                raw,
                new PageRenderOptions(CoverMaxWidth, CoverMaxHeight, 88));
            if (jpeg is null) return null;

            // 只确保一次目录存在，避免每本书都调用 CreateDirectory
            if (Interlocked.Exchange(ref _coversDirectoryEnsured, 1) == 0)
            {
                Directory.CreateDirectory(AppPaths.CoversDirectory);
            }

            var path = Path.Combine(AppPaths.CoversDirectory, fileName);
            await File.WriteAllBytesAsync(path, jpeg, ct).ConfigureAwait(false);
            return path;
        }
        catch
        {
            return null;
        }
    }
}
