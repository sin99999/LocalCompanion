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
}
