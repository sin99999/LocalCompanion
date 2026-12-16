using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LocalCompanion.Services;

/// <summary>
/// 会話に出た LaTeX を、表示用の HTML にする。
/// 保存した本文は変えない。TeX 本体は使わない。
/// </summary>
public static partial class ChatLatexHtml
{
    public static bool IsLanguage(string? language) =>
        language is not null
        && (language.Equals("latex", StringComparison.OrdinalIgnoreCase)
            || language.Equals("tex", StringComparison.OrdinalIgnoreCase)
            || language.Equals("math", StringComparison.OrdinalIgnoreCase));

    public static bool LooksLikeBlock(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var t = Repair(text);
        return t.Contains("\\documentclass", StringComparison.Ordinal)
               || t.Contains("\\begin{document}", StringComparison.Ordinal)
               || DisplayMathRegex().IsMatch(t)
               || BracketMathRegex().IsMatch(t);
    }

    public static string Repair(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var t = text.Replace("\r\n", "\n").Replace('\r', '\n');
        t = CommandBraceRegex().Replace(t, "\\$1{");
        t = BraceSpaceRegex().Replace(t, "{$1}");
        return t.Trim();
    }

    public static string ToBlockHtml(string? text)
    {
        var repaired = Repair(text);
        if (repaired.Length == 0)
            return string.Empty;

        var body = repaired;
        var begin = body.IndexOf("\\begin{document}", StringComparison.Ordinal);
        if (begin >= 0)
        {
            body = body[(begin + "\\begin{document}".Length)..];
            var end = body.IndexOf("\\end{document}", StringComparison.Ordinal);
            if (end >= 0)
                body = body[..end];
        }

        body = PreambleRegex().Replace(body, string.Empty);
        var sb = new StringBuilder();
        sb.Append("<div class=\"chat-math-block\">");

        var index = 0;
        foreach (Match match in BlockPieceRegex().Matches(body))
        {
            if (match.Index > index)
                AppendProse(sb, body[index..match.Index]);

            if (match.Groups["sec"].Success)
            {
                sb.Append("<p class=\"chat-heading lv2\">")
                    .Append(Esc(match.Groups["sec"].Value.Trim()))
                    .Append("</p>");
            }
            else if (match.Groups["item"].Success)
            {
                sb.Append("<p class=\"chat-math-item\">・ ")
                    .Append(FormatInline(match.Groups["item"].Value.Trim()))
                    .Append("</p>");
            }
            else if (match.Groups["display"].Success)
            {
                sb.Append("<div class=\"chat-math\">")
                    .Append(ToMathHtml(match.Groups["display"].Value))
                    .Append("</div>");
            }
            else if (match.Groups["bracket"].Success)
            {
                sb.Append("<div class=\"chat-math\">")
                    .Append(ToMathHtml(match.Groups["bracket"].Value))
                    .Append("</div>");
            }

            index = match.Index + match.Length;
        }

        if (index < body.Length)
            AppendProse(sb, body[index..]);

        sb.Append("</div>");
        return sb.ToString();
    }

    public static string FormatInline(string text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOfAny(['$', '\\']) < 0)
            return ChatInlineMarkupHtml.FormatPlain(text);

        var sb = new StringBuilder();
        var index = 0;
        foreach (Match match in InlineMathRegex().Matches(text))
        {
            var inner = FirstGroup(match);
            if (!LooksLikeMath(inner) && match.Value.StartsWith('$'))
                continue;

            if (match.Index > index)
                sb.Append(ChatInlineMarkupHtml.FormatPlain(text[index..match.Index]));

            sb.Append("<span class=\"chat-math-inline\">")
                .Append(ToMathHtml(inner))
                .Append("</span>");
            index = match.Index + match.Length;
        }

        if (index == 0)
            return ChatInlineMarkupHtml.FormatPlain(text);

        if (index < text.Length)
            sb.Append(ChatInlineMarkupHtml.FormatPlain(text[index..]));

        return sb.ToString();
    }

    public static string ToMathHtml(string? expr)
    {
        if (string.IsNullOrWhiteSpace(expr))
            return string.Empty;

        var t = Esc(expr.Trim());
        t = TextCommandRegex().Replace(t, "$1");
        t = t.Replace("\\,", " ").Replace("\\;", " ").Replace("\\!", string.Empty);
        t = t.Replace("\\left", string.Empty).Replace("\\right", string.Empty);
        t = GreekAndOps(t);
        t = FracRegex().Replace(t, m =>
            "<span class=\"chat-frac\"><span>" + ToMathHtml(m.Groups[1].Value)
            + "</span><span>" + ToMathHtml(m.Groups[2].Value) + "</span></span>");
        t = SuperRegex().Replace(t, m => "<sup>" + StripBraces(m.Groups[1].Value) + "</sup>");
        t = SubRegex().Replace(t, m => "<sub>" + StripBraces(m.Groups[1].Value) + "</sub>");
        t = LetterRegex().Replace(t, "<var>$1</var>");
        return t;
    }

    private static void AppendProse(StringBuilder sb, string text)
    {
        var trimmed = StripEnvironments(text).Trim();
        if (trimmed.Length == 0)
            return;

        foreach (var line in trimmed.Split('\n'))
        {
            var row = line.Trim();
            if (row.Length == 0 || row.StartsWith('\\'))
                continue;
            sb.Append("<p>").Append(FormatInline(row)).Append("</p>");
        }
    }

    private static string StripEnvironments(string text) =>
        EnvRegex().Replace(text, string.Empty);

    private static bool LooksLikeMath(string inner)
    {
        if (string.IsNullOrWhiteSpace(inner))
            return false;
        if (inner.Contains('\\') || inner.Contains('^') || inner.Contains('_') || inner.Contains('='))
            return true;
        return inner.Length <= 24 && LetterOnlyRegex().IsMatch(inner);
    }

    private static string GreekAndOps(string text)
    {
        var map = new (string Key, string Value)[]
        {
            ("\\alpha", "α"), ("\\beta", "β"), ("\\gamma", "γ"), ("\\delta", "δ"),
            ("\\theta", "θ"), ("\\lambda", "λ"), ("\\mu", "μ"), ("\\pi", "π"),
            ("\\sigma", "σ"), ("\\phi", "φ"), ("\\omega", "ω"),
            ("\\times", "×"), ("\\cdot", "·"), ("\\pm", "±"), ("\\leq", "≦"),
            ("\\geq", "≧"), ("\\neq", "≠"), ("\\approx", "≒"), ("\\infty", "∞"),
            ("\\rightarrow", "→"), ("\\to", "→"),
        };

        foreach (var (key, value) in map)
            text = text.Replace(key, value);
        return text;
    }

    private static string StripBraces(string text) =>
        text.StartsWith('{') && text.EndsWith('}') ? text[1..^1] : text;

    private static string FirstGroup(Match match)
    {
        for (var i = 1; i < match.Groups.Count; i++)
        {
            if (match.Groups[i].Success)
                return match.Groups[i].Value;
        }

        return string.Empty;
    }

    private static string Esc(string text) => WebUtility.HtmlEncode(text);

    [GeneratedRegex(@"\\(documentclass|usepackage|section\*?|begin|end|item|text|mathrm)\s*\{")]
    private static partial Regex CommandBraceRegex();

    [GeneratedRegex(@"\{\s*([^{}]*?)\s*\}")]
    private static partial Regex BraceSpaceRegex();

    [GeneratedRegex(@"\$\$([\s\S]+?)\$\$")]
    private static partial Regex DisplayMathRegex();

    [GeneratedRegex(@"\\\[([\s\S]+?)\\\]")]
    private static partial Regex BracketMathRegex();

    [GeneratedRegex(@"\\(?:documentclass|usepackage)\{[^}]*\}")]
    private static partial Regex PreambleRegex();

    [GeneratedRegex(@"\\section\*?\{(?<sec>[^}]*)\}|\\item\s+(?<item>[^\n\\]+)|\$\$(?<display>[\s\S]+?)\$\$|\\\[(?<bracket>[\s\S]+?)\\\]")]
    private static partial Regex BlockPieceRegex();

    [GeneratedRegex(@"\\(?:begin|end)\{[^}]+\}")]
    private static partial Regex EnvRegex();

    [GeneratedRegex(@"\$\$([\s\S]+?)\$\$|\\\[([\s\S]+?)\\\]|\\\(([\s\S]+?)\\\)|(?<!\$)\$(?!\$)([^$\n]+?)\$(?!\$)")]
    private static partial Regex InlineMathRegex();

    [GeneratedRegex(@"\\(?:text|mathrm)\{([^}]*)\}")]
    private static partial Regex TextCommandRegex();

    [GeneratedRegex(@"\\frac\{([^{}]+)\}\{([^{}]+)\}")]
    private static partial Regex FracRegex();

    [GeneratedRegex(@"\^(\{[^{}]+\}|[A-Za-z0-9])")]
    private static partial Regex SuperRegex();

    [GeneratedRegex(@"_(\{[^{}]+\}|[A-Za-z0-9])")]
    private static partial Regex SubRegex();

    [GeneratedRegex(@"(?<![A-Za-z])([A-Za-z])(?![A-Za-z])")]
    private static partial Regex LetterRegex();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]*$")]
    private static partial Regex LetterOnlyRegex();
}
