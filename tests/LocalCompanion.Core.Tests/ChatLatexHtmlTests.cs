using LocalCompanion.Models;
using LocalCompanion.Services;

namespace LocalCompanion.Core.Tests;

public sealed class ChatLatexHtmlTests
{
    [Fact]
    public void ToMathHtml_Emc2_UsesSuperscript()
    {
        var html = ChatLatexHtml.ToMathHtml("E = mc^2");
        Assert.Contains("<sup>2</sup>", html, StringComparison.Ordinal);
        Assert.Contains("<var>E</var>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("^2", html, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatInline_DollarFormula_RendersMath()
    {
        var html = ChatInlineMarkupHtml.Format("公式は $E=mc^2$ です");
        Assert.Contains("chat-math-inline", html, StringComparison.Ordinal);
        Assert.Contains("<sup>2</sup>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatInline_EllipseDollars_DropWhenTheyAreMathMarks()
    {
        var origin = ChatInlineMarkupHtml.Format("中心が原点 $(0,0)$ の場合");
        var compare = ChatInlineMarkupHtml.Format("通常 $a > b$ です");
        var closer = ChatInlineMarkupHtml.Format("Ax^2 + Bxy + Cy^2 + Dx + Ey + F =0 $$");
        Assert.Contains("(0,0)", origin, StringComparison.Ordinal);
        Assert.DoesNotContain("$", origin, StringComparison.Ordinal);
        Assert.Contains("a", compare, StringComparison.Ordinal);
        Assert.Contains("&gt;", compare, StringComparison.Ordinal);
        Assert.DoesNotContain("$", compare, StringComparison.Ordinal);
        Assert.Contains("=0", closer, StringComparison.Ordinal);
        Assert.DoesNotContain("$", closer, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatInline_Price_StaysPlain()
    {
        var html = ChatInlineMarkupHtml.Format("値段は $100 です");
        Assert.DoesNotContain("chat-math-inline", html, StringComparison.Ordinal);
        Assert.Contains("$100", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseBlocks_FencedLatex_IsMath()
    {
        var blocks = ChatRichContentParser.ParseBlocks(
            "```latex\n\\[E = mc^2\\]\n```",
            sentenceBreaks: false);
        var math = Assert.Single(blocks);
        Assert.Equal(ChatDisplayBlockKind.Math, math.Kind);
    }

    [Fact]
    public void ToBlockHtml_BrokenDocument_ShowsFormula()
    {
        var html = ChatLatexHtml.ToBlockHtml(
            """
            \documentclass { article }
            \begin { document }
            \[E = mc^2\]
            \end { document }
            """);
        Assert.Contains("chat-math", html, StringComparison.Ordinal);
        Assert.Contains("<sup>2</sup>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("documentclass", html, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArticleHtml_BrokenDocument_ShowsFormula()
    {
        var html = ChatConversationHtmlBuilder.BuildArticleHtml(
            new ChatConversationHtmlBuilder.Line(
                "Assistant",
                null,
                """
                公式です。
                \documentclass { article }
                \begin { document }
                \[E = mc^2\]
                \end { document }
                """,
                true));
        Assert.Contains("chat-math", html, StringComparison.Ordinal);
        Assert.Contains("<sup>2</sup>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("documentclass", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ToMathHtml_AngleBrackets_AreEscaped()
    {
        var html = ChatLatexHtml.ToMathHtml("a < b");
        Assert.Contains("&lt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("< b", html, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArticleHtml_InlineFormula_IsNotRawCaret()
    {
        var html = ChatConversationHtmlBuilder.BuildArticleHtml(
            new ChatConversationHtmlBuilder.Line("Assistant", null, "答えは $E=mc^2$ です。", true));
        Assert.Contains("chat-math-inline", html, StringComparison.Ordinal);
        Assert.Contains("<sup>2</sup>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArticleHtml_JammedOneLineLatexFence_ShowsPrettyFormula()
    {
        var raw =
            "修正版です。```latex\\documentclass{article} % 基本ドキュメントクラス\\usepackage[utf8]{inputenc}\\begin{document}\\subsection*{曲線の全長}\\[ ds^2 = g_{ij} \\, dx^i \\, dx^j \\]\\\\[ L(\\gamma) = \\int_a^b \\sqrt{g_{ij} \\left( \\frac{dx^i}{dt} \\right)} \\, dt \\\\この数式です。```";
        var blocks = ChatRichContentParser.ParseBlocks(raw, sentenceBreaks: true);
        Assert.Contains(blocks, b => b.Kind == ChatDisplayBlockKind.Math);

        var html = ChatConversationHtmlBuilder.BuildArticleHtml(
            new ChatConversationHtmlBuilder.Line("Assistant", null, raw, true));
        Assert.Contains("chat-math", html, StringComparison.Ordinal);
        Assert.Contains("曲線の全長", html, StringComparison.Ordinal);
        Assert.Contains("∫", html, StringComparison.Ordinal);
        Assert.DoesNotContain("documentclass", html, StringComparison.Ordinal);
        Assert.DoesNotContain("\\frac", html, StringComparison.Ordinal);
        Assert.DoesNotContain("\\[", html, StringComparison.Ordinal);
        Assert.Contains("chat-frac", html, StringComparison.Ordinal);
        Assert.DoesNotContain("&lt;span", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<var><var>", html, StringComparison.Ordinal);
        Assert.Contains("この数式です", html, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArticleHtml_JammedSchrodingerFence_KeepsHbarAndLaplacian()
    {
        var raw =
            "難しい数式です。```latex\\documentclass{article}\\begin{document}\\section*{時間依存シュレーディンガー方程式 (Time-Dependent Schrödinger Equation: TDSE)}\\\\[ i\\hbar \\frac{\\partial}{\\partial t} \\Psi(\\mathbf{r}, t) = \\hat{H} \\Psi(\\mathbf{r},t) \\\\この式の各要素は以下のように意味を持ちます。\\subsubsection*{項の定義}・$\\Psi(\\mathbf{r}, t)$: 波関数です。\\\\・$i$:虚数単位 ($\\sqrt{-1}$)です。\\\\・$\\hbar$: ディラック定数です。$$\\hat{H} = \\hat{T} + V$$\\\\[ \\hat{T} = -\\frac{\\hbar^2}{2m} \\nabla^2 \\\\ここで $m$ は粒子の質量、$ \\nabla^2$ はラプラシアン演算子です。```";
        var html = ChatConversationHtmlBuilder.BuildArticleHtml(
            new ChatConversationHtmlBuilder.Line("Assistant", null, raw, true));
        AssertSchrodingerHtml(html);
    }

    [Fact]
    public void BuildArticleHtml_StoredSchrodingerReply_KeepsHbarAndLaplacian()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "schrodinger-534.txt");
        if (!File.Exists(path))
            path = Path.GetFullPath(Path.Combine("fixtures", "schrodinger-534.txt"));
        var raw = File.ReadAllText(path);
        var html = ChatConversationHtmlBuilder.BuildArticleHtml(
            new ChatConversationHtmlBuilder.Line("Assistant", null, raw, true));
        AssertSchrodingerHtml(html);
        Assert.Contains("量子系において", html, StringComparison.Ordinal);
        Assert.Contains("ディラック定数", html, StringComparison.Ordinal);
        Assert.DoesNotContain("\\Psi", html, StringComparison.Ordinal);
    }

    private static void AssertSchrodingerHtml(string html)
    {
        Assert.Contains("ℏ", html, StringComparison.Ordinal);
        Assert.Contains("∇", html, StringComparison.Ordinal);
        Assert.Contains("∂", html, StringComparison.Ordinal);
        Assert.DoesNotContain("\\hbar", html, StringComparison.Ordinal);
        Assert.DoesNotContain("\\nabla", html, StringComparison.Ordinal);
        Assert.DoesNotContain("-<span class=\"chat-frac\"><span><sup>2</sup>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("\\\\・", html, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArticleHtml_StoredEulerReply_DropsLeftoverDollars()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "euler-536.txt");
        if (!File.Exists(path))
            path = Path.GetFullPath(Path.Combine("fixtures", "euler-536.txt"));
        var raw = File.ReadAllText(path);
        var html = ChatConversationHtmlBuilder.BuildArticleHtml(
            new ChatConversationHtmlBuilder.Line("Assistant", null, raw, true));
        Assert.Contains("π", html, StringComparison.Ordinal);
        Assert.Contains("<sup>iπ</sup>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("$$", html, StringComparison.Ordinal);
        Assert.DoesNotContain("\\pi", html, StringComparison.Ordinal);
        Assert.DoesNotContain("$1$", html, StringComparison.Ordinal);
        Assert.DoesNotContain("$0$", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ToBlockHtml_SectionTitleWithNestedBraces_KeepsFullTitle()
    {
        var html = ChatLatexHtml.ToBlockHtml(
            """
            \begin{document}
            \section*{I. 群 $G$ とリー代数 $\mathfrak{g}$ の関係}
            \[ [\xi_a, \xi_b] = C^k_{ab} \xi_k \]
            \end{document}
            """);
        Assert.Contains("リー代数", html, StringComparison.Ordinal);
        Assert.Contains("関係", html, StringComparison.Ordinal);
        Assert.DoesNotContain("\\mathfrak", html, StringComparison.Ordinal);
        Assert.Contains("ξ", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ToMathHtml_FracAndSqrt_DoNotDoubleEscapeAngleBrackets()
    {
        var frac = ChatLatexHtml.ToMathHtml(@"\frac{a < b}{c}");
        var sqrt = ChatLatexHtml.ToMathHtml(@"\sqrt{a < b}");

        Assert.Contains("&lt;", frac, StringComparison.Ordinal);
        Assert.DoesNotContain(" lt;", frac, StringComparison.Ordinal);
        Assert.Contains("&lt;", sqrt, StringComparison.Ordinal);
        Assert.DoesNotContain(" lt;", sqrt, StringComparison.Ordinal);
    }

    [Fact]
    public void ToMathHtml_KeepsOperatorNamesAndRespectsCommandBoundaries()
    {
        var trig = ChatLatexHtml.ToMathHtml(@"\sin(x) + \cos(x) + \log(n) + \lim_{x \to 0}");
        var top = ChatLatexHtml.ToMathHtml(@"A^\top");

        Assert.Contains("sin", trig, StringComparison.Ordinal);
        Assert.Contains("cos", trig, StringComparison.Ordinal);
        Assert.Contains("log", trig, StringComparison.Ordinal);
        Assert.Contains("lim", trig, StringComparison.Ordinal);
        Assert.Contains("→", trig, StringComparison.Ordinal);
        Assert.Contains("⊤", top, StringComparison.Ordinal);
        Assert.DoesNotContain("→p", top, StringComparison.Ordinal);
    }

    [Fact]
    public void ToMathHtml_NthRootAndManyFractions_AreRendered()
    {
        var cube = ChatLatexHtml.ToMathHtml(@"\sqrt[3]{8}");
        var tenFracs = string.Join(" + ", Enumerable.Repeat(@"\frac{1}{2}", 10));
        var html = ChatLatexHtml.ToMathHtml(tenFracs);

        Assert.Contains("<sup>3</sup>", cube, StringComparison.Ordinal);
        Assert.Contains("√(", cube, StringComparison.Ordinal);
        Assert.DoesNotContain("[3]", cube, StringComparison.Ordinal);
        Assert.DoesNotContain(@"\frac", html, StringComparison.Ordinal);
    }
}
