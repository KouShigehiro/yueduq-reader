using System.Text.RegularExpressions;
using YueDuq.Core.Models;

namespace YueDuq.Core.Utils;

/// <summary>从文件名解析出的分类标签（存储规范键，未识别为 null）。</summary>
public sealed record FileTags(string? Language, string? Layout, string? Content, string? Rating)
{
    /// <summary>未解析出任何标签。</summary>
    public static FileTags Empty { get; } = new(null, null, null, null);

    public bool IsEmpty => Language is null && Layout is null && Content is null && Rating is null;
}

/// <summary>
/// 文件名方括号标签解析：如 [CN][Manga][R18] 标题.cbz → 语言 / 内容 / 分级。
/// 支持半角 [] 与全角【】；同一维度出现多个标签时取最先出现的那个。
/// </summary>
public static partial class FileTagParser
{
    [GeneratedRegex(@"[\[【]([^\[\]【】]{1,24})[\]】]")]
    private static partial Regex BracketTagRegex();

    /// <summary>从文件名（可含扩展名）解析分类标签。</summary>
    public static FileTags ParseFromFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return FileTags.Empty;
        }

        string? language = null, layout = null, content = null, rating = null;

        foreach (Match match in BracketTagRegex().Matches(fileName))
        {
            var token = match.Groups[1].Value.Trim();
            if (token.Length == 0)
            {
                continue;
            }

            if (language is null && TagCatalog.Match(TagDimension.Language, token) is { } l)
            {
                language = l.Key;
                continue;
            }

            if (layout is null && TagCatalog.Match(TagDimension.Layout, token) is { } la)
            {
                layout = la.Key;
                continue;
            }

            if (content is null && TagCatalog.Match(TagDimension.Content, token) is { } c)
            {
                content = c.Key;
                continue;
            }

            if (rating is null && TagCatalog.Match(TagDimension.Rating, token) is { } r)
            {
                rating = r.Key;
            }
        }

        return new FileTags(language, layout, content, rating);
    }
}
