using System.Text;
using System.Text.RegularExpressions;

namespace OCRPlus.Services;

/// <summary>
/// F1 智能合并换行：只处理输入文本并返回合并结果，不改写 OCR 原文（原文由结果窗保存）。
/// 规则：
/// - 中文（含全角标点）行内断行直接拼接；英文/数字单词之间补一个空格；
/// - 保留空行、列表项、标题、引用/表格/代码块边界；
/// - 行尾为句末标点或无法判断是否应连接时保留换行；
/// - 保留未合并处的原始换行符（含 CRLF）。
/// </summary>
public static class TextProcessingService
{
    private static readonly Regex BoundaryLineRegex = new(
        @"^(?:#{1,6}(?:\s|$)|[-*+•·]\s+|\d+[.)、]\s+|>\s?|```|\|)",
        RegexOptions.Compiled);

    private readonly record struct LinePiece(string Content, string Ending);

    /// <summary>对文本执行一次合并；重复调用结果保持一致。</summary>
    public static string MergeLines(string? input)
    {
        if (string.IsNullOrEmpty(input)) return input ?? "";

        var lines = SplitLines(input);
        var output = new List<LinePiece>(lines.Count);
        foreach (var line in lines)
        {
            if (output.Count > 0)
            {
                var prev = output[^1];
                if (CanMerge(prev.Content, line.Content))
                {
                    string separator = JoinSeparator(prev.Content.TrimEnd(), line.Content.TrimStart());
                    string merged = prev.Content.TrimEnd() + separator + line.Content.TrimStart();
                    output[^1] = new LinePiece(merged, line.Ending);
                    continue;
                }
            }
            output.Add(line);
        }

        var sb = new StringBuilder(input.Length);
        foreach (var line in output)
        {
            sb.Append(line.Content);
            sb.Append(line.Ending);
        }
        return sb.ToString();
    }

    internal static bool CanMerge(string previousContent, string nextContent)
    {
        string prev = previousContent.TrimEnd();
        string next = nextContent.TrimStart();
        if (prev.Length == 0 || next.Length == 0) return false;
        if (BoundaryLineRegex.IsMatch(previousContent.TrimStart()) ||
            BoundaryLineRegex.IsMatch(nextContent.TrimStart()))
            return false;

        char last = prev[^1];
        char first = next[0];
        if (EndsWithTerminalPunctuation(prev)) return false;

        bool cjkLast = IsCjkOrFullwidth(last);
        bool cjkFirst = IsCjkOrFullwidth(first);
        if (cjkLast && cjkFirst) return true;
        if (IsAsciiAlnum(last) && IsAsciiAlnum(first)) return true;
        if ((last is ',' or ';' or ':') && IsAsciiAlnum(first)) return true;
        return false; // 无法判断时保留换行（含中英混排边界）
    }

    internal static string JoinSeparator(string prevTrimmedEnd, string nextTrimmedStart)
    {
        if (prevTrimmedEnd.Length == 0 || nextTrimmedStart.Length == 0) return "";
        char last = prevTrimmedEnd[^1];
        char first = nextTrimmedStart[0];
        if (IsCjkOrFullwidth(last) || IsCjkOrFullwidth(first)) return "";
        return " ";
    }

    private static bool EndsWithTerminalPunctuation(string text)
    {
        int i = text.Length - 1;
        // 跳过句末标点后的闭合引号/括号，例如 “你好。”
        while (i >= 0 && text[i] is '"' or '\'' or '”' or '’' or '」' or '』' or '）' or ')' or '】' or ']' or '}' or '》')
            i--;
        if (i < 0) return false;
        return text[i] is '。' or '！' or '？' or '.' or '!' or '?' or '…';
    }

    private static bool IsAsciiAlnum(char c) =>
        (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static bool IsCjkOrFullwidth(char c) =>
        (c >= 0x4E00 && c <= 0x9FFF) ||   // CJK 统一表意文字
        (c >= 0x3400 && c <= 0x4DBF) ||   // 扩展 A
        (c >= 0x3040 && c <= 0x30FF) ||   // 平假名/片假名
        (c >= 0xAC00 && c <= 0xD7AF) ||   // 韩文音节
        (c >= 0x3000 && c <= 0x303F) ||   // CJK 标点
        (c >= 0xFF00 && c <= 0xFFEF);     // 全角字符

    private static List<LinePiece> SplitLines(string input)
    {
        var result = new List<LinePiece>();
        int start = 0;
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '\r')
            {
                string ending = i + 1 < input.Length && input[i + 1] == '\n' ? "\r\n" : "\r";
                result.Add(new LinePiece(input[start..i], ending));
                if (ending == "\r\n") i++;
                start = i + 1;
            }
            else if (c == '\n')
            {
                result.Add(new LinePiece(input[start..i], "\n"));
                start = i + 1;
            }
        }
        if (start < input.Length || result.Count == 0 || input.EndsWith('\n') || input.EndsWith('\r'))
        {
            // 末尾换行会保留为最后一个空行（Ending=""），使输出与输入逐字符对应
            if (start <= input.Length)
                result.Add(new LinePiece(input[start..], ""));
        }
        return result;
    }
}