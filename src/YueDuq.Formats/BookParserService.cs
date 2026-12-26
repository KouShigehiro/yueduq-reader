using YueDuq.Core.Abstractions;
using YueDuq.Core.Models;
using YueDuq.Formats.Comic;
using YueDuq.Formats.Epub;
using YueDuq.Formats.Mobi;
using YueDuq.Formats.Pdf;

namespace YueDuq.Formats;

/// <summary>格式解析器工厂：按 BookFormat 打开统一文档模型。</summary>
public sealed class BookParserService : IBookParser
{
    public bool CanParse(BookFormat format)
        => format.IsReflowable() || format.IsFixedLayout();

    public async Task<IBookDocument> OpenAsync(string filePath, BookFormat format, CancellationToken ct = default)
        => format switch
        {
            BookFormat.Epub => await EpubBookAdapter.OpenAsync(filePath, ct).ConfigureAwait(false),
            BookFormat.Pdf => await PdfBook.OpenAsync(filePath, ct).ConfigureAwait(false),
            BookFormat.Mobi or BookFormat.Azw3 => await MobiBook.OpenAsync(filePath, format, ct).ConfigureAwait(false),
            BookFormat.Cbz or BookFormat.Cbr or BookFormat.Zip or BookFormat.Rar
                => await ComicArchiveBook.OpenAsync(filePath, format, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException($"不支持的格式：{format.DisplayName()}"),
        };
}
