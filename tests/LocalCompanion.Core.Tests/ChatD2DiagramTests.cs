using LocalCompanion.Services;

namespace LocalCompanion.Core.Tests;

public sealed class ChatD2DiagramTests
{
    private const string Sample =
        """
        A["頻繁な金型トラブル発生"]
        A -> C["洗浄が不十分"]
        C -> D["手順にバラつきがある"]
        """;

    [Fact]
    public void LooksLike_ArrowAndLabels_IsDiagram()
    {
        Assert.True(ChatD2Diagram.LooksLike(Sample));
    }

    [Fact]
    public void LooksLike_PlainSentence_IsNotDiagram()
    {
        Assert.False(ChatD2Diagram.LooksLike("条件は A -> B なら進む、という話です。"));
    }

    [Fact]
    public void Repair_JammedSource_SplitsLines()
    {
        var jammed = "style symptom fill:#fccA[\"頻繁な金型トラブル発生\"]A -> C[\"洗浄が不十分\"]";
        var repaired = ChatD2Diagram.Repair(jammed);
        Assert.Contains('\n', repaired);
        Assert.Contains("A ->", repaired, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_Sample_ContainsLabels()
    {
        var svg = ChatD2Diagram.ToSvg(Sample);
        Assert.Contains("<svg", svg, StringComparison.Ordinal);
        Assert.Contains("頻繁な金型トラブル発生", svg, StringComparison.Ordinal);
        Assert.Contains("洗浄が不十分", svg, StringComparison.Ordinal);
        Assert.Contains("<path", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("<line ", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_CommentLeftoverStartingWithLetter_IsNotANode()
    {
        var svg = ChatD2Diagram.ToSvg(
            """
            A["開始"]
            Bについても同様の原因が流れるB
            A -> C["終わり"]
            """);
        Assert.Contains("開始", svg, StringComparison.Ordinal);
        Assert.Contains("終わり", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("同様の原因", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_StyleFill_UsesDeclaredColor()
    {
        var svg = ChatD2Diagram.ToSvg(
            """
            style symptom fill:#fcc
            A["症状"]:::symptom
            A -> B["原因"]
            """);
        Assert.Contains("#fcc", svg, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ParseBlocks_FencedD2_IsDiagram()
    {
        var blocks = ChatRichContentParser.ParseBlocks("```d2\n" + Sample + "\n```", sentenceBreaks: false);
        var diagram = Assert.Single(blocks);
        Assert.Equal(LocalCompanion.Models.ChatDisplayBlockKind.Diagram, diagram.Kind);
    }

    [Fact]
    public void ParseBlocks_JammedMiniD2_KeepsNodeLabels()
    {
        const string jammed =
            "# なぜなぜ分析の因果推移と解決への道# スタイル定義style symptom fill:#fcc, stroke:#333, stroke-width:2pxstyle cause_minor fill:#ffeb99, stroke:#888, shape=ellipsestyle root_cause fill:#ff6347, stroke:#b00, shape=rectangle, padding:10pxstyle solution fill:#aaffaa, stroke:#008000, shape=rounded, padding:10px# --- STEP1: 現象の定義 (Symptoms) ---subgraph 現状の課題（Symptom / 現象）A[\"頻繁な金型トラブル発生\"]:::symptomB[\"手動でのサビ取り・清掃に多大な時間が必要\"]:::symptomend# --- STEP2: なぜ？を繰り返す (Why Analysis) ---A -> C[\"使用後の洗浄/乾燥が不十分である\"]:::cause_minorC -> D[\"手順や管理方法にバラつきがある\"]:::cause_minorD -> E[\"作業者が判断で対応しており、仕組みがない\"]:::cause_minorE -> F[\"予防保全の考え方が浸透していない\"]:::root_cause# Bについても同様の原因が流れるB -> CC -> DD -> G[\"マニュアル/チェックリストが存在しない\"]:::cause_minorG -> H[\"業務プロセスが属人化している\"]:::root_cause# --- STEP3: 真因の特定と対策へ繋げる (Root Cause & Solutions) ---F --> I[\"真因：対症療法型の保守体制であり、リスク予測ができていないこと\"]:::root_causeH --> J[\"真因：標準化された「予知保全」プロトコルが存在しないこと\"]:::root_causeI --> K1[\"アクション1: 防錆・乾燥SOP（標準作業手順）の義務化\"]:::solutionI --> K2[\"アクション2: 環境監視アラートシステムの導入（湿度など）\"]:::solutionJ --> L1[\"アクション3: トラブルログの自動収集・データ分析基盤構築\"]:::solution";

        var graph = ChatD2Diagram.Parse(jammed);
        Assert.Contains(graph.Nodes, node => node.Label == "手動でのサビ取り・清掃に多大な時間が必要");
        Assert.DoesNotContain(graph.Nodes, node => node.Label.Contains("同様の原因", StringComparison.Ordinal));

        var html = ChatConversationHtmlBuilder.BuildArticleHtml(
            new ChatConversationHtmlBuilder.Line("Assistant", null, "図です。\n" + jammed + "\n読み方です。", true));
        Assert.Contains("chat-d2", html, StringComparison.Ordinal);
        Assert.Contains("頻繁な金型トラブル発生", html, StringComparison.Ordinal);
        Assert.Contains("予防保全の考え方が浸透していない", html, StringComparison.Ordinal);
        Assert.Contains("手動でのサビ取り", html, StringComparison.Ordinal);
        Assert.Contains("トラブルログ", html, StringComparison.Ordinal);
        Assert.Contains("#fcc", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("style symptom", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("同様の原因", html, StringComparison.Ordinal);
    }
}
