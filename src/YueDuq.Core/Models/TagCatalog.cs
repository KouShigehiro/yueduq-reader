namespace YueDuq.Core.Models;

/// <summary>文件名标签的四个分类维度。</summary>
public enum TagDimension
{
    Language,
    Layout,
    Content,
    Rating,
}

/// <summary>
/// 一个分类标签的定义：规范键 + 各语言显示名 + 用于文件名匹配的别名集合。
/// 数据来源：漫画收藏常见的 [CN] [Photo] [R18] 等方括号标签命名规范。
/// </summary>
public sealed record TagDefinition(
    string Key,
    TagDimension Dimension,
    string ZhCn,
    string ZhTw,
    string En,
    params string[] Aliases)
{
    /// <summary>当前界面语言（简体中文）下的显示名。</summary>
    public string DisplayName => ZhCn;
}

/// <summary>文件名标签目录：语言 / 版式 / 内容 / 分级 四维度的全部已知标签。</summary>
public static class TagCatalog
{
    /// <summary>全部标签定义（按维度分组、组内按展示顺序）。</summary>
    public static IReadOnlyList<TagDefinition> All { get; } =
    [
        // 语言
        new("CN", TagDimension.Language, "中文", "中文", "Chinese", "CN", "ZH", "Chinese", "中文", "简体", "简体中文", "繁体", "繁体中文"),
        new("EN", TagDimension.Language, "英文", "英文", "English", "EN", "English", "英文", "英语"),
        new("ESP", TagDimension.Language, "西班牙文", "西班牙文", "Spanish", "ESP", "ES", "Spanish", "西班牙文", "西班牙语"),
        new("JP", TagDimension.Language, "日文", "日文", "Japanese", "JP", "JA", "Japanese", "日文", "日语"),
        new("KO", TagDimension.Language, "韩文", "韩文", "Korean", "KO", "KR", "Korean", "韩文", "韩语"),
        new("DE", TagDimension.Language, "德文", "德文", "German", "DE", "German", "德文", "德语"),
        new("FR", TagDimension.Language, "法文", "法文", "French", "FR", "French", "法文", "法语"),
        new("IT", TagDimension.Language, "意大利文", "意大利文", "Italian", "IT", "Italian", "意大利文", "意大利语"),
        new("PT", TagDimension.Language, "葡萄牙文", "葡萄牙文", "Portuguese", "PT", "Portuguese", "葡萄牙文", "葡萄牙语"),
        new("RU", TagDimension.Language, "俄文", "俄文", "Russian", "RU", "Russian", "俄文", "俄语"),
        new("TH", TagDimension.Language, "泰文", "泰文", "Thai", "TH", "Thai", "泰文", "泰语"),
        new("VI", TagDimension.Language, "越南文", "越南文", "Vietnamese", "VI", "Vietnamese", "越南文", "越南语"),
        new("ID", TagDimension.Language, "印尼文", "印尼文", "Indonesian", "ID", "Indonesian", "印尼文", "印尼语", "印度尼西亚文"),
        new("AR", TagDimension.Language, "阿拉伯文", "阿拉伯文", "Arabic", "AR", "Arabic", "阿拉伯文", "阿拉伯语"),
        new("TR", TagDimension.Language, "土耳其文", "土耳其文", "Turkish", "TR", "Turkish", "土耳其文", "土耳其语"),

        // 版式
        new("Vert", TagDimension.Layout, "窄版", "窄版", "Vertical", "Vert", "Vertical", "窄版"),
        new("Horiz", TagDimension.Layout, "宽版", "宽版", "Horizontal", "Horiz", "Horizontal", "宽版"),

        // 内容
        new("Photo", TagDimension.Content, "图片", "圖片", "Photo", "Photo", "Image", "Img", "Picture", "图片", "圖片"),
        new("Manga", TagDimension.Content, "漫画", "漫畫", "Manga", "Manga", "Comic", "漫画", "漫畫"),

        // 分级
        new("AllAges", TagDimension.Rating, "全年龄", "全年齡", "All Ages", "All Ages", "AllAges", "ALL", "全年龄", "全年齡"),
        new("R18", TagDimension.Rating, "R18", "R18", "R18", "R18", "R-18", "18+", "18禁"),
        new("R18G", TagDimension.Rating, "R18G", "R18G", "R18G", "R18G", "R-18G"),
    ];

    /// <summary>
    /// 预计算的（维度, 规范化别名）→ 标签定义 查找表。
    /// 避免在每次匹配时对全部别名重复执行 Normalize 与线性扫描（导入热路径）。
    /// </summary>
    private static readonly Dictionary<(TagDimension Dimension, string NormalizedAlias), TagDefinition> AliasLookup = BuildAliasLookup();

    private static Dictionary<(TagDimension, string), TagDefinition> BuildAliasLookup()
    {
        var lookup = new Dictionary<(TagDimension, string), TagDefinition>(
            capacity: All.Sum(d => d.Aliases.Length),
            comparer: AliasKeyComparer.Instance);

        foreach (var definition in All)
        {
            foreach (var alias in definition.Aliases)
            {
                var normalized = Normalize(alias);
                if (normalized.Length == 0)
                {
                    continue;
                }

                lookup.TryAdd((definition.Dimension, normalized), definition);
            }
        }

        return lookup;
    }

    /// <summary>按维度匹配文件名中的标签文本（忽略大小写与空白，接受短代码 / 英文全称 / 中文名）。</summary>
    public static TagDefinition? Match(TagDimension dimension, string token)
    {
        var normalized = Normalize(token);
        if (normalized.Length == 0)
        {
            return null;
        }

        return AliasLookup.TryGetValue((dimension, normalized), out var definition) ? definition : null;
    }

    /// <summary>按规范键跨维度查找定义。</summary>
    public static TagDefinition? ByKey(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        foreach (var definition in All)
        {
            if (string.Equals(definition.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return definition;
            }
        }

        return null;
    }

    /// <summary>规范键 → 当前界面显示名；未知键原样返回；null 返回 null。</summary>
    public static string? DisplayName(string? key)
        => string.IsNullOrEmpty(key) ? null : (ByKey(key)?.DisplayName ?? key);

    /// <summary>标签在所属维度内的定义顺序，用于筛选列表排序；未知键排在最后。</summary>
    public static int OrderIndex(TagDimension dimension, string key)
    {
        for (var i = 0; i < All.Count; i++)
        {
            var definition = All[i];
            if (definition.Dimension == dimension &&
                string.Equals(definition.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    /// <summary>去除空白字符（先计数再精确分配，避免中间数组与二次裁剪）。</summary>
    private static string Normalize(string token)
    {
        var nonSpaceCount = 0;
        foreach (var ch in token)
        {
            if (!char.IsWhiteSpace(ch)) nonSpaceCount++;
        }

        if (nonSpaceCount == token.Length) return token;
        if (nonSpaceCount == 0) return "";

        return string.Create(nonSpaceCount, token, static (span, src) =>
        {
            var length = 0;
            foreach (var ch in src)
            {
                if (!char.IsWhiteSpace(ch))
                {
                    span[length++] = ch;
                }
            }
        });
    }
}

/// <summary>别名查找键比较器：维度精确匹配，别名忽略大小写。</summary>
internal sealed class AliasKeyComparer : IEqualityComparer<(TagDimension Dimension, string NormalizedAlias)>
{
    public static readonly AliasKeyComparer Instance = new();

    public bool Equals((TagDimension Dimension, string NormalizedAlias) x, (TagDimension Dimension, string NormalizedAlias) y)
        => x.Dimension == y.Dimension
           && string.Equals(x.NormalizedAlias, y.NormalizedAlias, StringComparison.OrdinalIgnoreCase);

    public int GetHashCode((TagDimension Dimension, string NormalizedAlias) obj)
        => HashCode.Combine(obj.Dimension, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.NormalizedAlias));
}
