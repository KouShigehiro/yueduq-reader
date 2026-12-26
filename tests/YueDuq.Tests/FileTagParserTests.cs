using YueDuq.Core.Utils;
using Xunit;

namespace YueDuq.Tests;

/// <summary>文件名方括号标签解析测试。</summary>
public sealed class FileTagParserTests
{
    [Theory]
    [InlineData("[CN][Manga][R18] 某漫画.cbz", "CN", null, "Manga", "R18")]
    [InlineData("[Chinese] Title [Photo].zip", "CN", null, "Photo", null)]
    [InlineData("[jp][vert][r18g] x.cbz", "JP", "Vert", null, "R18G")]
    [InlineData("[CN][JP] 同维度取首个.cbz", "CN", null, null, null)]
    [InlineData("普通书名.epub", null, null, null, null)]
    [InlineData("【CN】全角括号.epub", "CN", null, null, null)]
    [InlineData("[All Ages][Comic] y.cbz", null, null, "Manga", "AllAges")]
    [InlineData("[ALL] Beastars #12.cbz", null, null, null, "AllAges")]
    [InlineData("[Horiz][R-18] z.cbz", null, "Horiz", null, "R18")]
    [InlineData("[ESP] 西班牙文.pdf", "ESP", null, null, null)]
    [InlineData("[] 空标签.cbz", null, null, null, null)]
    [InlineData("[中文][图片] 中文标签.cbz", "CN", null, "Photo", null)]
    public void ParseFromFileName_RecognizesTags(
        string fileName,
        string? language,
        string? layout,
        string? content,
        string? rating)
    {
        var tags = FileTagParser.ParseFromFileName(fileName);

        Assert.Equal(language, tags.Language);
        Assert.Equal(layout, tags.Layout);
        Assert.Equal(content, tags.Content);
        Assert.Equal(rating, tags.Rating);
    }

    [Fact]
    public void ParseFromFileName_NullOrBlank_ReturnsEmpty()
    {
        Assert.True(FileTagParser.ParseFromFileName(null).IsEmpty);
        Assert.True(FileTagParser.ParseFromFileName("").IsEmpty);
        Assert.True(FileTagParser.ParseFromFileName("   ").IsEmpty);
    }
}
