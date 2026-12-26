namespace YueDuq.Core.Models;

/// <summary>图书格式。</summary>
public enum BookFormat
{
    Unknown = 0,
    Epub = 1,
    Pdf = 2,
    Mobi = 3,
    Azw3 = 4,
    Cbz = 5,
    Cbr = 6,
    Zip = 7,
    Rar = 8,
}

public static class BookFormatExtensions
{
    /// <summary>允许导入的扩展名集合（小写，含点）。</summary>
    public static readonly string[] SupportedExtensions =
    [
        ".epub", ".pdf", ".mobi", ".azw", ".azw3",
        ".cbz", ".cbr", ".zip", ".rar",
    ];

    public static BookFormat FromExtension(string extension)
    {
        return extension.ToLowerInvariant() switch
        {
            ".epub" => BookFormat.Epub,
            ".pdf" => BookFormat.Pdf,
            ".mobi" => BookFormat.Mobi,
            ".azw" or ".azw3" => BookFormat.Azw3,
            ".cbz" => BookFormat.Cbz,
            ".cbr" => BookFormat.Cbr,
            ".zip" => BookFormat.Zip,
            ".rar" => BookFormat.Rar,
            _ => BookFormat.Unknown,
        };
    }

    /// <summary>是否为重排版式（EPUB / MOBI）。</summary>
    public static bool IsReflowable(this BookFormat format) =>
        format is BookFormat.Epub or BookFormat.Mobi or BookFormat.Azw3;

    /// <summary>是否为固定版式（PDF / 漫画归档）。</summary>
    public static bool IsFixedLayout(this BookFormat format) =>
        format is BookFormat.Pdf or BookFormat.Cbz or BookFormat.Cbr or BookFormat.Zip or BookFormat.Rar;

    public static string DisplayName(this BookFormat format) => format switch
    {
        BookFormat.Epub => "EPUB",
        BookFormat.Pdf => "PDF",
        BookFormat.Mobi => "MOBI",
        BookFormat.Azw3 => "AZW3",
        BookFormat.Cbz => "CBZ",
        BookFormat.Cbr => "CBR",
        BookFormat.Zip => "ZIP",
        BookFormat.Rar => "RAR",
        _ => "未知",
    };
}
