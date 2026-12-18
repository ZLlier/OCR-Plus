using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>F1 智能合并换行：需求表格用例、CRLF、重复合并与保守边界。</summary>
public class TextProcessingServiceTests
{
    [Theory]
    [InlineData("人工智能正在改变工\n作方式。", "人工智能正在改变工作方式。")]
    [InlineData("Hello\nworld", "Hello world")]
    [InlineData("第一段。\n\n第二段。", "第一段。\n\n第二段。")]
    [InlineData("1. 苹果\n2. 香蕉", "1. 苹果\n2. 香蕉")]
    [InlineData("# 标题\n正文", "# 标题\n正文")]
    public void RequiredTableCases(string input, string expected)
    {
        Assert.Equal(expected, TextProcessingService.MergeLines(input));
    }

    [Fact]
    public void CrlfCases_PreserveBoundaries_AndMergeInlineBreaks()
    {
        Assert.Equal("人工智能正在改变工作方式。",
            TextProcessingService.MergeLines("人工智能正在改变工\r\n作方式。"));
        Assert.Equal("Hello world", TextProcessingService.MergeLines("Hello\r\nworld"));
        Assert.Equal("第一段。\r\n\r\n第二段。",
            TextProcessingService.MergeLines("第一段。\r\n\r\n第二段。"));
        Assert.Equal("1. 苹果\r\n2. 香蕉",
            TextProcessingService.MergeLines("1. 苹果\r\n2. 香蕉"));
        Assert.Equal("# 标题\r\n正文",
            TextProcessingService.MergeLines("# 标题\r\n正文"));
    }

    [Fact]
    public void RepeatedMerge_IsIdempotent()
    {
        string input = "人工智能正在改变工\n作方式。\nHello\nworld\n第一段。\n\n第二段。";
        string once = TextProcessingService.MergeLines(input);
        string twice = TextProcessingService.MergeLines(once);
        Assert.Equal(once, twice);
        Assert.Equal("人工智能正在改变工作方式。\nHello world\n第一段。\n\n第二段。", once);
    }

    [Fact]
    public void ConservativeCases_PreserveUnknownOrParagraphBoundaries()
    {
        // 句末标点视为段落边界，无法判断的符号断行保留
        Assert.Equal("第一段。\n第二段。", TextProcessingService.MergeLines("第一段。\n第二段。"));
        Assert.Equal("Hello!\nworld", TextProcessingService.MergeLines("Hello!\nworld"));
        Assert.Equal("A-\nB", TextProcessingService.MergeLines("A-\nB"));
        Assert.Equal("甲\n——\n乙", TextProcessingService.MergeLines("甲\n——\n乙"));
        // 中英混排边界无法判断时保留换行；英文逗号后补空格
        Assert.Equal("使用\nOCR识别", TextProcessingService.MergeLines("使用\nOCR识别"));
        Assert.Equal("OCR\n识别", TextProcessingService.MergeLines("OCR\n识别"));
        Assert.Equal("Hello, world", TextProcessingService.MergeLines("Hello,\nworld"));
        // 其它标题/列表/引用/表格/代码块边界保留
        Assert.Equal("## 二级标题\n正文", TextProcessingService.MergeLines("## 二级标题\n正文"));
        Assert.Equal("- 项目一\n- 项目二", TextProcessingService.MergeLines("- 项目一\n- 项目二"));
        Assert.Equal("> 引用\n正文", TextProcessingService.MergeLines("> 引用\n正文"));
        Assert.Equal("| a | b |\n| c | d |", TextProcessingService.MergeLines("| a | b |\n| c | d |"));
        Assert.Equal("```\ncode\n```", TextProcessingService.MergeLines("```\ncode\n```"));
    }

    [Fact]
    public void PreservesTrailingNewline_AndHandlesEmptyOrNull()
    {
        Assert.Equal("", TextProcessingService.MergeLines(""));
        Assert.Equal("", TextProcessingService.MergeLines(null));
        Assert.Equal("Hello world\n", TextProcessingService.MergeLines("Hello\nworld\n"));
        Assert.Equal("人工智能正在改变工作方式。\r\n",
            TextProcessingService.MergeLines("人工智能正在改变工\r\n作方式。\r\n"));
    }
}