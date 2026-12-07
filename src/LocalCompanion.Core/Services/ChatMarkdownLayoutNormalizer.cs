using System.Text;
using System.Text.RegularExpressions;

namespace LocalCompanion.Services;

/// <summary>
/// 改行なしで返る Markdown 風テキストを表示用に整形する。
/// DB・読み上げ原文には適用しない。
/// </summary>
public static partial class ChatMarkdownLayoutNormalizer
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var t = text.Replace("\r\n", "\n").Replace('\r', '\n');
        t = BreakTagRegex().Replace(t, "\n");
        t = LatexArrowRegex().Replace(t, "→");

        // テーブル行の結合: | ... | | ... |
        t = MergedTableRowRegex().Replace(t, "|\n|");

        // ---### / ---####
        t = HorizontalRuleWithHeadingRegex().Replace(t, "\n---\n${heading}");

        // 単独の ---（表の |---| は触らない）
        t = BreakJammedHorizontalRules(t);

        // 見出し #〜######（#include のような英字直後は見出しにしない）
        t = MarkdownHeadingRegex().Replace(t, "\n${heading}");

        // 行だけの *** は区切り。題の付いた ***ラベル だけ箇条書き＋太字にする
        t = PromoteAsteriskRules(t);
        t = LeadingTripleStarRegex().Replace(t, "* **");
        t = JammedTripleStarRegex().Replace(t, "\n* **");

        // *箇条書き（**太字**は除外）— マッチは * のみ
        t = InlineBulletRegex().Replace(t, "\n* ");
        t = JammedBulletRegex().Replace(t, "\n*");

        // 行頭以外の | で始まる表行
        t = InlineTableRowRegex().Replace(t, "\n$0");

        // 行頭|なしの A | B | C 形式を表行に
        t = PromotePipeDelimitedLines(t);

        // タブ区切りの行列（モデルが | を使わないとき）
        t = PromoteTabDelimitedTables(t);

        // 行頭の - リスト（テーブル行内の --- は触らない）
        t = ApplyDashBulletBreaks(t);

        t = ExcessiveNewlinesRegex().Replace(t, "\n\n");
        return t.Trim();
    }

    internal static string StripHeadingPrefix(string line) =>
        TryReadHeading(line, out _, out var title) ? title : line.Trim();

    internal static bool TryReadHeading(string line, out int level, out string title)
    {
        level = 0;
        title = string.Empty;
        var match = HeadingLineRegex().Match(line.Trim());
        if (!match.Success)
            return false;

        level = match.Groups[1].Value.Length;
        title = match.Groups[2].Value.Trim();
        return title.Length > 0;
    }

    internal static bool HasUnclosedBold(string line)
    {
        var pairs = 0;
        for (var i = 0; i < line.Length - 1; i++)
        {
            if (line[i] != '*' || line[i + 1] != '*')
                continue;

            pairs++;
            i++;
        }

        return pairs % 2 == 1;
    }

    internal static bool IsHorizontalRuleLine(string line)
    {
        var trimmed = line.Trim();
        return HorizontalRuleOnlyRegex().IsMatch(trimmed)
            || HashRuleOnlyRegex().IsMatch(trimmed);
    }

    private static string PromoteAsteriskRules(string text)
    {
        var lines = text.Split('\n');
        var changed = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!AsteriskRuleRegex().IsMatch(lines[i].Trim()))
                continue;

            lines[i] = "---";
            changed = true;
        }

        return changed ? string.Join('\n', lines) : text;
    }

    internal static bool LooksLikeMarkdownTable(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length < 5 || !line.StartsWith('|') || !line.EndsWith('|'))
                continue;

            var pipes = 0;
            foreach (var ch in line)
            {
                if (ch == '|')
                    pipes++;
            }

            if (pipes >= 3)
                return true;
        }

        return false;
    }

    internal static bool IsTableNoiseLine(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0)
            return true;

        return TableNoiseLineRegex().IsMatch(trimmed);
    }

    private static string BreakJammedHorizontalRules(string text)
    {
        var lines = text.Split('\n');
        var sb = new StringBuilder(text.Length + 8);
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                sb.Append('\n');

            var line = lines[i];
            if (line.Contains('|'))
                sb.Append(line);
            else
                sb.Append(HorizontalRuleRegex().Replace(line, "\n---\n"));
        }

        return sb.ToString();
    }

    private static string PromoteTabDelimitedTables(string text)
    {
        var lines = text.Split('\n');
        var result = new List<string>(lines.Length);
        var i = 0;
        while (i < lines.Length)
        {
            if (!TryTabRowColumnCount(lines[i], out var columns) || columns < 2)
            {
                result.Add(lines[i++]);
                continue;
            }

            var start = i;
            i++;
            while (i < lines.Length && TryTabRowColumnCount(lines[i], out var next) && next == columns)
                i++;

            if (i - start < 2)
            {
                result.Add(lines[start]);
                continue;
            }

            for (var r = start; r < i; r++)
            {
                var cells = lines[r].Trim().Split('\t').Select(c => c.Trim());
                result.Add("| " + string.Join(" | ", cells) + " |");
            }
        }

        return string.Join('\n', result);
    }

    private static bool TryTabRowColumnCount(string line, out int columns)
    {
        columns = 0;
        if (line.Contains('|') || !line.Contains('\t'))
            return false;

        var cells = line.Trim().Split('\t');
        if (cells.Length < 2)
            return false;

        columns = cells.Length;
        return true;
    }

    private static string ApplyDashBulletBreaks(string text)
    {
        var lines = text.Split('\n');
        var sb = new StringBuilder(text.Length + 8);
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                sb.Append('\n');

            var line = lines[i];
            if (line.Contains('|') || ListLinePrefixRegex().IsMatch(line))
                sb.Append(line);
            else
                sb.Append(InlineDashBulletRegex().Replace(line, "\n- "));
        }

        return sb.ToString();
    }

    private static string PromotePipeDelimitedLines(string text)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('|') || !trimmed.Contains('|'))
                continue;

            if (ListLinePrefixRegex().IsMatch(trimmed))
                continue;

            var cells = trimmed
                .Trim('|')
                .Split('|')
                .Select(c => c.Trim())
                .Where(c => c.Length > 0)
                .ToList();

            if (cells.Count >= 2)
                lines[i] = "| " + string.Join(" | ", cells) + " |";
        }

        return string.Join('\n', lines);
    }

    [GeneratedRegex(@"\|\s*\|")]
    private static partial Regex MergedTableRowRegex();

    [GeneratedRegex(@"(?<!\n)---+(?<heading>#{1,6})")]
    private static partial Regex HorizontalRuleWithHeadingRegex();

    [GeneratedRegex(@"(?<!\n)---+(?!#)")]
    private static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"(?<!\n)(?<heading>#{1,6})(?![A-Za-z])(?=\s*\S)")]
    private static partial Regex MarkdownHeadingRegex();

    [GeneratedRegex(@"^(#{1,6})(?![A-Za-z])\s*(.+)$")]
    private static partial Regex HeadingLineRegex();

    [GeneratedRegex(@"(?m)^\*\*\*(?![*\s])")]
    private static partial Regex LeadingTripleStarRegex();

    [GeneratedRegex(@"(?<=[^\s*])\*\*\*(?![*\s])")]
    private static partial Regex JammedTripleStarRegex();

    [GeneratedRegex(@"(?<=[^\s*])\*(?!\*)(?=\s+\S)")]
    private static partial Regex JammedBulletRegex();

    [GeneratedRegex(@"(?<!\*)\*(?!\*)(?=[^\s*\n【])")]
    private static partial Regex InlineBulletRegex();

    [GeneratedRegex(@"(?<!\n)\|\s*(?=[^\n|]+\|)")]
    private static partial Regex InlineTableRowRegex();

    [GeneratedRegex(@"(?<!\n)-\s+(?=\S)(?<![0-9])")]
    private static partial Regex InlineDashBulletRegex();

    [GeneratedRegex(@"^-{3,}$")]
    private static partial Regex HorizontalRuleOnlyRegex();

    [GeneratedRegex(@"^#{1,6}$")]
    private static partial Regex HashRuleOnlyRegex();

    [GeneratedRegex(@"^\*{3,}$")]
    private static partial Regex AsteriskRuleRegex();

    [GeneratedRegex(@"(?i)<br\s*/?>")]
    private static partial Regex BreakTagRegex();

    [GeneratedRegex(@"\$\\(?:rightarrow|to)\$")]
    private static partial Regex LatexArrowRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExcessiveNewlinesRegex();

    [GeneratedRegex(@"^\s*(?:[-*•]\s+|\d+\.(?:\s+|(?!\d)))")]
    private static partial Regex ListLinePrefixRegex();

    [GeneratedRegex(@"^[-:|]+$|^:?-{1,2}:?$")]
    private static partial Regex TableNoiseLineRegex();
}
