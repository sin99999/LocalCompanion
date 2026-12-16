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
}
