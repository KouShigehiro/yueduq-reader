using SkiaSharp;
using YueDuq.Core.Abstractions;

namespace YueDuq.Formats.Rendering;

/// <summary>基于 SkiaSharp 的图片工具：尺寸读取、等比缩放与 JPEG 编码。</summary>
public static class ImageRendering
{
    /// <summary>仅读取图片头部的尺寸信息（不解码完整像素）。失败返回 null。</summary>
    public static PageSize? TryGetImageSize(byte[] raw)
    {
        try
        {
            using var data = SKData.CreateCopy(raw);
            using var codec = SKCodec.Create(data);
            if (codec is null) return null;
            return new PageSize(codec.Info.Width, codec.Info.Height);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>把任意格式图片解码后等比缩放至限制尺寸内，并编码为 JPEG。失败返回 null。</summary>
    public static byte[]? NormalizeToJpeg(byte[] raw, PageRenderOptions options)
    {
        try
        {
            using var decoded = SKBitmap.Decode(raw);
            if (decoded is null) return null;

            using var fitted = FitTo(decoded, options.MaxWidthPx, options.MaxHeightPx);
            using var image = SKImage.FromBitmap(fitted);
            using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, options.JpegQuality);
            return encoded?.ToArray();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>把 SKBitmap 编码为 JPEG 字节。</summary>
    public static byte[]? EncodeJpeg(SKBitmap bitmap, int quality = 85)
    {
        try
        {
            using var image = SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, quality);
            return encoded?.ToArray();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>等比缩放到目标范围内；不足限制时返回原图的副本。</summary>
    private static SKBitmap FitTo(SKBitmap source, int maxWidth, int maxHeight)
    {
        double scale = Math.Min(
            maxWidth / (double)source.Width,
            maxHeight / (double)source.Height);

        if (scale >= 1.0)
        {
            return source.Copy() ?? throw new InvalidOperationException("图片复制失败。");
        }

        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
        int height = Math.Max(1, (int)Math.Round(source.Height * scale));

        var resized = source.Resize(
            new SKImageInfo(width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

        return resized ?? throw new InvalidOperationException("图片缩放失败。");
    }
}
