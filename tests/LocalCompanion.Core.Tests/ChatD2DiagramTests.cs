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
    public void ToSvg_CommentJammedOntoQuotedNode_KeepsJapaneseLabel()
    {
        var svg = ChatD2Diagram.ToSvg(
            "# 原因B[\"メンテナンス/トラブルが多い\"]# B -> A[\"機械稼働率が上がらない\"]");
        Assert.Contains("メンテナンス/トラブルが多い", svg, StringComparison.Ordinal);
        Assert.Contains("機械稼働率が上がらない", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_HeaderJammedOntoQuotedNode_KeepsLaterLabels()
    {
        var svg = ChatD2Diagram.ToSvg(
            "# 大分類C1[\"メンテナンス頻度/量が多い\"]# C1 -> A[\"機械稼働率が上がらない\"] # トラブル対応の多さ C2[\"予期せぬ停止時間が長い\"]");
        Assert.Contains("メンテナンス頻度/量が多い", svg, StringComparison.Ordinal);
        Assert.Contains("予期せぬ停止時間が長い", svg, StringComparison.Ordinal);
        Assert.Contains("機械稼働率が上がらない", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_BidirectionalChain_KeepsBothLabels()
    {
        var svg = ChatD2Diagram.ToSvg("A[\"現象\"] <-> B[\"金型が錆びる\"] <-> C[\"作業環境\"]");
        Assert.Contains("現象", svg, StringComparison.Ordinal);
        Assert.Contains("金型が錆びる", svg, StringComparison.Ordinal);
        Assert.Contains("作業環境", svg, StringComparison.Ordinal);
        Assert.Contains("<path", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_BraceWrappedInnerNodes_KeepsLabels()
    {
        var svg = ChatD2Diagram.ToSvg("A[\"現象\"] <-> B <-> {C1[金型腐食]} / {C2[多すぎによる保守限界]}");
        Assert.Contains("現象", svg, StringComparison.Ordinal);
        Assert.Contains("金型腐食", svg, StringComparison.Ordinal);
        Assert.Contains("多すぎによる保守限界", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_SameIdWithDifferentLabels_KeepsBoth()
    {
        var svg = ChatD2Diagram.ToSvg(
            "C2[\"作業環境・外部要因\"]C2 -> C <-> {C2[多すぎによる保守限界]}");
        Assert.Contains("作業環境・外部要因", svg, StringComparison.Ordinal);
        Assert.Contains("多すぎによる保守限界", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_LongLabel_DoesNotSplitAWord()
    {
        var svg = ChatD2Diagram.ToSvg("A[\"発生頻度の高い故障 / 部品の早期消耗\"]");
        Assert.Contains("早期消耗", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_LatexArrowInsideLabel_StaysWhole()
    {
        var svg = ChatD2Diagram.ToSvg(
            "G --> I[手順不在 $\\rightarrow$ スキルばらつき $\\rightarrow$ 対応時間の不均一化]");
        Assert.Contains("手順不在", svg, StringComparison.Ordinal);
        Assert.Contains("→", svg, StringComparison.Ordinal);
        Assert.Contains("スキルばらつき", svg, StringComparison.Ordinal);
        Assert.Contains("不均一化", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("rightarrow", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("$", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildBody_ParenthesizedArrowChain_IsDiagram()
    {
        var html = ChatConversationHtmlBuilder.BuildBodyWithLinks(
            "```(金型数が多い) -> (メンテ工数増大) -> (稼働率低下)```",
            sentenceBreaks: true);
        Assert.Contains("chat-d2", html, StringComparison.Ordinal);
        Assert.Contains("金型数が多い", html, StringComparison.Ordinal);
        Assert.Contains("メンテ工数増大", html, StringComparison.Ordinal);
        Assert.Contains("稼働率低下", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<pre", html, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildBody_GluedMermaid_IsDiagram()
    {
        var html = ChatConversationHtmlBuilder.BuildBodyWithLinks(
            "```mermaidgraph TDA[機械停止時間が長い] --> B(不十分なメンテナンス体制)A --> C(非効率なトラブル対応)```",
            sentenceBreaks: true);
        Assert.Contains("chat-d2", html, StringComparison.Ordinal);
        Assert.Contains("機械停止時間が長い", html, StringComparison.Ordinal);
        Assert.Contains("不十分なメンテナンス体制", html, StringComparison.Ordinal);
        Assert.Contains("非効率なトラブル対応", html, StringComparison.Ordinal);
        Assert.DoesNotContain("mermaidgraph", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">TDA<", html, StringComparison.Ordinal);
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

    [Fact]
    public void ToSvg_WordContainingStyleInsideLabel_StaysIntact()
    {
        var svg = ChatD2Diagram.ToSvg("A[\"lifestyle guide\"] -> B[\"end\"]");

        Assert.Contains("<svg", svg, StringComparison.Ordinal);
        Assert.Contains("lifestyle guide", svg, StringComparison.Ordinal);
        Assert.Contains("end", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_ClassBeforeArrow_AppliesFillWithoutFakeNode()
    {
        var svg = ChatD2Diagram.ToSvg(
            """
            style dark fill:#111111
            A["暗い"]:::dark -> B["次"]
            """);

        Assert.Contains("#111111", svg, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#ffffff", svg, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(">dark<", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_SpaceBeforeStyleInsideLabel_StaysIntact()
    {
        var svg = ChatD2Diagram.ToSvg("A[\"guide style sheet\"] -> B[\"end\"]");

        Assert.Contains("guide style sheet", svg, StringComparison.Ordinal);
        Assert.Contains("end", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void ToSvg_D2EdgeLabel_IsRendered()
    {
        var svg = ChatD2Diagram.ToSvg("A[\"開始\"] -> B[\"終了\"]: 原因");

        Assert.Contains("開始", svg, StringComparison.Ordinal);
        Assert.Contains("終了", svg, StringComparison.Ordinal);
        Assert.Contains("原因", svg, StringComparison.Ordinal);
    }
}
