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
               || t.Contains("\\usepackage", StringComparison.Ordinal)
               || t.Contains("\\subsection", StringComparison.Ordinal)
               || DisplayMathRegex().IsMatch(t)
               || BracketMathRegex().IsMatch(t);
    }

    public static string Repair(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var t = text.Replace("\r\n", "\n").Replace('\r', '\n');
        t = t.Replace("\\\\[", "\\[").Replace("\\\\]", "\\]");
        t = MissingSlashRegex().Replace(t, "\\$1{");
        t = CommandBreakRegex().Replace(t, "\n");
        t = CommandBraceRegex().Replace(t, "\\$1{");
        t = BraceSpaceRegex().Replace(t, "{$1}");
        t = LineCommentRegex().Replace(t, string.Empty);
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
        body = LabelRegex().Replace(body, string.Empty);
        var sb = new StringBuilder();
        sb.Append("<div class=\"chat-math-block\">");

        var index = 0;
        while (index < body.Length)
        {
            if (!TryNextPiece(body, index, out var piece))
                break;

            if (piece.Start > index)
                AppendProse(sb, body[index..piece.Start]);

            switch (piece.Kind)
            {
                case PieceKind.Heading:
                    sb.Append("<p class=\"chat-heading lv2\">")
                        .Append(FormatInline(piece.Text.Trim()))
                        .Append("</p>");
                    break;
                case PieceKind.Item:
                    sb.Append("<p class=\"chat-math-item\">・ ")
                        .Append(FormatInline(piece.Text.Trim()))
                        .Append("</p>");
                    break;
                default:
                    sb.Append("<div class=\"chat-math\">")
                        .Append(ToMathHtml(piece.Text))
                        .Append("</div>");
                    break;
            }

            index = piece.End;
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
                sb.Append(LeftoverInline(text[index..match.Index]));

            sb.Append("<span class=\"chat-math-inline\">")
                .Append(ToMathHtml(inner))
                .Append("</span>");
            index = match.Index + match.Length;
        }

        if (index == 0)
            return LeftoverInline(text);

        if (index < text.Length)
            sb.Append(LeftoverInline(text[index..]));

        return sb.ToString();
    }

    public static string ToMathHtml(string? expr)
    {
        if (string.IsNullOrWhiteSpace(expr))
            return string.Empty;

        var escaped = Esc(expr.Trim().Replace("$$", string.Empty).Replace("$", string.Empty));
        return ToMathHtmlEscaped(escaped);
    }

    private static string ToMathHtmlEscaped(string escaped)
    {
        var t = escaped.Replace("&amp;=", "=").Replace("&amp;", " ");
        t = t.Replace("\\\\", " ");
        t = TextCommandRegex().Replace(t, "$1");
        t = UnwrapCommands(t);
        t = t.Replace("\\,", " ").Replace("\\;", " ").Replace("\\:", " ").Replace("\\!", string.Empty);
        t = t.Replace("\\qquad", " ").Replace("\\quad", " ");
        t = t.Replace("\\left", string.Empty).Replace("\\right", string.Empty);
        t = GreekAndOps(t);
        t = ReplaceSqrt(t);
        t = ReplaceFrac(t);
        t = t.Replace("\\{", "{").Replace("\\}", "}");
        t = SuperRegex().Replace(t, m => "<sup>" + StripBraces(m.Groups[1].Value) + "</sup>");
        t = SubRegex().Replace(t, m => "<sub>" + StripBraces(m.Groups[1].Value) + "</sub>");
        t = LeftoverCommandRegex().Replace(t, string.Empty);
        t = t.Replace("{", string.Empty).Replace("}", string.Empty);
        return WrapBareLetters(t);
    }

    private static string LeftoverInline(string text)
    {
        if (text.Contains("$$", StringComparison.Ordinal))
            text = text.Replace("$$", string.Empty, StringComparison.Ordinal);
        if (!text.Contains('\\', StringComparison.Ordinal))
            return ChatInlineMarkupHtml.FormatPlain(text);
        var pretty = ToMathHtml(text);
        return pretty.Length == 0 ? ChatInlineMarkupHtml.FormatPlain(text) : pretty;
    }

    private static void AppendProse(StringBuilder sb, string text)
    {
        var trimmed = StripEnvironments(text).Replace("\\\\", "\n").Trim();
        if (trimmed.Length == 0)
            return;

        foreach (var line in trimmed.Split('\n'))
        {
            var row = line.Trim();
            if (row.Length == 0)
                continue;
            if (row.StartsWith('\\') && !row.StartsWith("\\[", StringComparison.Ordinal)
                && !row.StartsWith("\\(", StringComparison.Ordinal)
                && !row.Contains('$'))
                continue;
            sb.Append("<p>").Append(FormatInline(row)).Append("</p>");
        }
    }

    private static bool TryNextPiece(string body, int from, out Piece piece)
    {
        piece = default;
        Piece? best = null;

        void Consider(Piece? candidate)
        {
            if (candidate is null)
                return;
            if (best is null || candidate.Value.Start < best.Value.Start)
                best = candidate;
        }

        var heading = HeadingRegex().Match(body, from);
        if (heading.Success && TryReadBrace(body, heading.Index + heading.Length - 1, out var title, out var headingEnd))
            Consider(new Piece(heading.Index, headingEnd + 1, PieceKind.Heading, title));

        var item = ItemRegex().Match(body, from);
        if (item.Success)
            Consider(new Piece(item.Index, item.Index + item.Length, PieceKind.Item, item.Groups[1].Value));

        var display = DisplayMathRegex().Match(body, from);
        if (display.Success)
            Consider(new Piece(display.Index, display.Index + display.Length, PieceKind.Math, display.Groups[1].Value));

        var bracket = BracketMathRegex().Match(body, from);
        if (bracket.Success)
            Consider(new Piece(bracket.Index, bracket.Index + bracket.Length, PieceKind.Math, bracket.Groups[1].Value));

        var equation = EquationRegex().Match(body, from);
        if (equation.Success)
            Consider(new Piece(equation.Index, equation.Index + equation.Length, PieceKind.Math, equation.Groups[1].Value));

        if (best is null)
            return false;

        piece = best.Value;
        return true;
    }

    private static string UnwrapCommands(string text)
    {
        var t = text;
        for (var i = 0; i < 6; i++)
        {
            var next = WrapCommandRegex().Replace(t, "$1");
            if (next == t)
                return t;
            t = next;
        }

        return t;
    }

    private static string ReplaceFrac(string text)
    {
        var t = text;
        for (var n = 0; n < 64; n++)
        {
            var at = t.IndexOf("\\frac", StringComparison.Ordinal);
            if (at < 0)
                return t;
            if (!TryReadBrace(t, at + 5, out var num, out var numEnd))
                return t;
            if (!TryReadBrace(t, numEnd + 1, out var den, out var denEnd))
                return t;
            t = t[..at]
                + "<span class=\"chat-frac\"><span>" + ToMathHtmlEscaped(num)
                + "</span><span>" + ToMathHtmlEscaped(den) + "</span></span>"
                + t[(denEnd + 1)..];
        }

        return t;
    }

    private static string ReplaceSqrt(string text)
    {
        var t = text;
        for (var n = 0; n < 64; n++)
        {
            var at = t.IndexOf("\\sqrt", StringComparison.Ordinal);
            if (at < 0)
                return t;

            var cursor = at + 5;
            while (cursor < t.Length && char.IsWhiteSpace(t[cursor]))
                cursor++;

            string? rootIndex = null;
            if (cursor < t.Length && t[cursor] == '[')
            {
                var closeBracket = t.IndexOf(']', cursor + 1);
                if (closeBracket > cursor)
                {
                    rootIndex = t[(cursor + 1)..closeBracket].Trim();
                    cursor = closeBracket + 1;
                }
            }

            if (!TryReadBrace(t, cursor, out var inner, out var end))
                return t;

            var prefix = string.IsNullOrEmpty(rootIndex)
                ? "√("
                : "<sup>" + ToMathHtmlEscaped(rootIndex) + "</sup>√(";
            t = t[..at] + prefix + ToMathHtmlEscaped(inner) + ")" + t[(end + 1)..];
        }

        return t;
    }

    private static bool TryReadBrace(string text, int from, out string inner, out int end)
    {
        inner = string.Empty;
        end = -1;
        var i = from;
        while (i < text.Length && text[i] != '{')
            i++;
        if (i >= text.Length || text[i] != '{')
            return false;

        var depth = 0;
        var start = i + 1;
        for (; i < text.Length; i++)
        {
            if (text[i] == '{')
                depth++;
            else if (text[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    inner = text[start..i];
                    end = i;
                    return true;
                }
            }
        }

        return false;
    }

    private static string StripEnvironments(string text) =>
        EnvRegex().Replace(text, string.Empty);

    private static bool LooksLikeMath(string inner)
    {
        if (string.IsNullOrWhiteSpace(inner))
            return false;
        if (inner.Contains('\\') || inner.Contains('^') || inner.Contains('_') || inner.Contains('='))
            return true;
        if (inner.Length <= 24 && LetterOnlyRegex().IsMatch(inner))
            return true;
        if (inner.Length <= 4 && inner.All(char.IsDigit))
            return true;
        if (inner.Length > 32 || !inner.All(IsMathSymbol))
            return false;
        return inner.Any(char.IsLetter) || inner.Any(char.IsDigit);
    }

    private static bool IsMathSymbol(char ch) =>
        char.IsLetterOrDigit(ch) || ch is ' ' or ',' or '(' or ')' or '[' or ']' or '.' or '+' or '-' or '/' or '<' or '>';

    private static readonly Dictionary<string, string> CommandMap = new(StringComparer.Ordinal)
    {
        ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["delta"] = "δ",
        ["epsilon"] = "ε", ["varepsilon"] = "ε", ["zeta"] = "ζ", ["eta"] = "η",
        ["theta"] = "θ", ["vartheta"] = "ϑ", ["lambda"] = "λ", ["mu"] = "μ",
        ["xi"] = "ξ", ["pi"] = "π", ["rho"] = "ρ", ["varrho"] = "ϱ",
        ["sigma"] = "σ", ["varsigma"] = "ς", ["tau"] = "τ", ["phi"] = "φ",
        ["varphi"] = "φ", ["chi"] = "χ", ["psi"] = "ψ", ["omega"] = "ω",
        ["Gamma"] = "Γ", ["Delta"] = "Δ", ["Theta"] = "Θ", ["Lambda"] = "Λ",
        ["Xi"] = "Ξ", ["Pi"] = "Π", ["Sigma"] = "Σ", ["Phi"] = "Φ",
        ["Psi"] = "Ψ", ["Omega"] = "Ω",
        ["times"] = "×", ["cdot"] = "·", ["pm"] = "±", ["mp"] = "∓",
        ["leq"] = "≦", ["le"] = "≦", ["geq"] = "≧", ["ge"] = "≧",
        ["neq"] = "≠", ["ne"] = "≠", ["approx"] = "≒", ["equiv"] = "≡",
        ["sim"] = "∼", ["simeq"] = "≃", ["propto"] = "∝", ["infty"] = "∞",
        ["rightarrow"] = "→", ["to"] = "→", ["leftarrow"] = "←",
        ["leftrightarrow"] = "↔", ["Rightarrow"] = "⇒", ["implies"] = "⇒",
        ["Leftrightarrow"] = "⇔", ["iff"] = "⇔", ["mapsto"] = "↦",
        ["dots"] = "…", ["ldots"] = "…", ["cdots"] = "⋯",
        ["langle"] = "⟨", ["rangle"] = "⟩", ["partial"] = "∂",
        ["hbar"] = "ℏ", ["nabla"] = "∇", ["ell"] = "ℓ",
        ["top"] = "⊤", ["perp"] = "⊥", ["parallel"] = "∥",
        ["in"] = "∈", ["notin"] = "∉", ["subset"] = "⊂", ["subseteq"] = "⊆",
        ["cup"] = "∪", ["cap"] = "∩", ["forall"] = "∀", ["exists"] = "∃",
        ["emptyset"] = "∅", ["oplus"] = "⊕", ["otimes"] = "⊗",
        ["int"] = "∫", ["iint"] = "∬", ["iiint"] = "∭", ["oint"] = "∮",
        ["sum"] = "∑", ["prod"] = "∏",
        ["sin"] = "sin", ["cos"] = "cos", ["tan"] = "tan",
        ["sinh"] = "sinh", ["cosh"] = "cosh", ["tanh"] = "tanh",
        ["sec"] = "sec", ["csc"] = "csc", ["cot"] = "cot",
        ["log"] = "log", ["ln"] = "ln", ["exp"] = "exp",
        ["lim"] = "lim", ["max"] = "max", ["min"] = "min",
        ["sup"] = "sup", ["inf"] = "inf", ["det"] = "det",
        ["arg"] = "arg", ["ker"] = "ker", ["dim"] = "dim",
        ["mod"] = "mod", ["deg"] = "deg", ["gcd"] = "gcd",
    };

    private static string GreekAndOps(string text) =>
        CommandTokenRegex().Replace(text, m =>
            CommandMap.TryGetValue(m.Groups[1].Value, out var replacement) ? replacement : m.Value);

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

    private static string WrapBareLetters(string text)
    {
        var sb = new StringBuilder(text.Length + 16);
        var inMarkup = false;
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '<')
            {
                inMarkup = true;
                if (i + 1 < text.Length && text[i + 1] == '/')
                    depth = Math.Max(0, depth - 1);
                else
                    depth++;
            }

            if (!inMarkup && depth == 0 && char.IsAsciiLetter(ch)
                && (i == 0 || !char.IsAsciiLetter(text[i - 1]))
                && (i + 1 == text.Length || !char.IsAsciiLetter(text[i + 1])))
            {
                sb.Append("<var>").Append(ch).Append("</var>");
            }
            else
            {
                sb.Append(ch);
            }

            if (ch == '>')
                inMarkup = false;
        }

        return sb.ToString();
    }

    private static string Esc(string text) => WebUtility.HtmlEncode(text);

    private enum PieceKind { Heading, Item, Math }

    private readonly record struct Piece(int Start, int End, PieceKind Kind, string Text);

    [GeneratedRegex(@"\\(documentclass|usepackage|section\*?|subsection\*?|subsubsection\*?|begin|end|item|text|mathrm|label|title|author|date|geometry)\s*\{")]
    private static partial Regex CommandBraceRegex();

    [GeneratedRegex(@"\{\s*([^{}]*?)\s*\}")]
    private static partial Regex BraceSpaceRegex();

    [GeneratedRegex(@"\$\$([\s\S]+?)\$\$")]
    private static partial Regex DisplayMathRegex();

    [GeneratedRegex(@"\\\[([\s\S]+?)(?:\\\]|\\\\(?=[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}]|$))")]
    private static partial Regex BracketMathRegex();

    [GeneratedRegex(@"\\(?:documentclass|usepackage|geometry|title|author|date)(?:\[[^]]*])?\{[^}]*\}|\\maketitle\b")]
    private static partial Regex PreambleRegex();

    [GeneratedRegex(@"(?<!\\)(?=\\(?:documentclass|usepackage|geometry|title|author|date|maketitle|begin|end|section\*?|subsection\*?|subsubsection\*?|item|label|\[))")]
    private static partial Regex CommandBreakRegex();

    [GeneratedRegex(@"(?<!\\)\b(documentclass|usepackage|begin|end|section\*?|subsection\*?|subsubsection\*?)\s*\{")]
    private static partial Regex MissingSlashRegex();

    [GeneratedRegex(@"(?m)(?<!\\)%.*$")]
    private static partial Regex LineCommentRegex();

    [GeneratedRegex(@"\\label\{[^}]*\}")]
    private static partial Regex LabelRegex();

    [GeneratedRegex(@"\\(?:section|subsection|subsubsection)\*?\{")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"\\item\s+([^\n\\]+)")]
    private static partial Regex ItemRegex();

    [GeneratedRegex(@"\\begin\{(?:equation|align)\*?\}([\s\S]*?)\\end\{(?:equation|align)\*?\}")]
    private static partial Regex EquationRegex();

    [GeneratedRegex(@"\\(?:begin|end)\{[^}]+\}")]
    private static partial Regex EnvRegex();

    [GeneratedRegex(@"\$\$([\s\S]+?)\$\$|\\\[([\s\S]+?)(?:\\\]|\\\\(?=[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}]|$))|\\\(([\s\S]+?)\\\)|(?<!\$)\$(?!\$)([^$\n]+?)\$(?!\$)")]
    private static partial Regex InlineMathRegex();

    [GeneratedRegex(@"\\(?:text|mathrm|mathbf|mathit|operatorname)\{([^{}]*)\}")]
    private static partial Regex TextCommandRegex();

    [GeneratedRegex(@"\\(?:mathbb|mathfrak|mathcal|mathrm|mathbf|mathit|dot|hat|tilde|bar|vec)\{([^{}]*)\}")]
    private static partial Regex WrapCommandRegex();

    [GeneratedRegex(@"\^(\{[^{}]+\}|[A-Za-z0-9])")]
    private static partial Regex SuperRegex();

    [GeneratedRegex(@"_(\{[^{}]+\}|[A-Za-z0-9])")]
    private static partial Regex SubRegex();

    [GeneratedRegex(@"\\([A-Za-z]+)")]
    private static partial Regex CommandTokenRegex();

    [GeneratedRegex(@"\\[A-Za-z]+")]
    private static partial Regex LeftoverCommandRegex();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]*$")]
    private static partial Regex LetterOnlyRegex();
}
