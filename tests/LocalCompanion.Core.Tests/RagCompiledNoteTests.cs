using LocalCompanion.Models;
using LocalCompanion.Services;
using Microsoft.Data.Sqlite;

namespace LocalCompanion.Core.Tests;

public sealed class RagCompiledNoteTests
{
    private static RagCompiledNote House { get; } = new(1, "a.txt", "午後十時の所在", "屋敷にいた", null);

    [Fact]
    public void Accept_AddsTheOtherClaimAndLeavesTheFinishedNote()
    {
        var added = RagCompiledNoteBook.Accept(
            [House],
            "b.txt",
            [new RagCompiledProposal("午後十時の所在", "港にいた", "午後十時の所在")]);

        var note = Assert.Single(added);
        Assert.Equal("港にいた", note.Claim);
        Assert.Equal(1, note.ConflictsWith);
        Assert.Equal("屋敷にいた", House.Claim);
        Assert.Equal(2, note.Id);
    }

    [Fact]
    public void Accept_SkipsASecondWordingOfTheSameTitleOnTheSameSource()
    {
        var added = RagCompiledNoteBook.Accept(
            [House],
            "a.txt",
            [new RagCompiledProposal("午後十時の所在", "港にいた", null)]);

        Assert.Empty(added);
        Assert.Equal("屋敷にいた", House.Claim);
    }

    [Fact]
    public void Accept_SkipsTheSameClaimAndAPreambleTitle()
    {
        var same = RagCompiledNoteBook.Accept(
            [House],
            "a.txt",
            [new RagCompiledProposal("午後十時の所在", "屋敷にいた", null)]);
        Assert.Empty(same);

        var preamble = RagCompiledNoteBook.Accept(
            [],
            "a.txt",
            [new RagCompiledProposal("以下が抽出された概念です。午後十時.md", "港にいた", null)]);
        Assert.Empty(preamble);
        Assert.True(RagCompiledNoteBook.TitleRejected(new string('あ', 61)));
        Assert.False(RagCompiledNoteBook.TitleRejected(new string('あ', 60)));
    }

    [Fact]
    public void Accept_DropsAConflictTargetThatDoesNotExist()
    {
        var added = RagCompiledNoteBook.Accept(
            [],
            "a.txt",
            [new RagCompiledProposal("午後十時の所在", "港にいた", "存在しない題")]);

        var note = Assert.Single(added);
        Assert.Null(note.ConflictsWith);
    }

    [Fact]
    public void Parse_KeepsFourCardsAndDropsABrokenBlock()
    {
        var reply = """
            前書きは無視する
            TITLE: 午後十時の所在
            CLAIM: 屋敷にいた
            CONFLICTS: NONE
            ---
            TITLE: 午後十時の目撃
            CLAIM: 港にいた
            CONFLICTS: 午後十時の所在
            ---
            CLAIM: 題が無い
            ---
            TITLE: 五件目
            CLAIM: 五件目まで残る
            CONFLICTS: NONE
            ---
            TITLE: 六件目
            CLAIM: 六件目まで残る
            CONFLICTS: NONE
            ---
            TITLE: 七件目
            CLAIM: これは捨てる
            CONFLICTS: NONE
            """;

        var cards = RagCompiledNoteParser.Parse(reply);

        Assert.Equal(4, cards.Count);
        Assert.Null(cards[0].ConflictsWithTitle);
        Assert.Equal("午後十時の所在", cards[1].ConflictsWithTitle);
        Assert.Equal("六件目", cards[3].Title);
    }

    [Fact]
    public void Match_FindsTheTitleInsideTheQuestion()
    {
        var notes = new[]
        {
            House,
            new RagCompiledNote(2, "b.txt", "午後十時の所在", "港にいた", 1),
        };

        var hits = RagCompiledNoteBook.Match(notes, "午後十時の所在はどこですか");

        Assert.Equal(2, hits.Count);
        Assert.Empty(RagCompiledNoteBook.Match(notes, "天気"));

        var fromHarbor = RagCompiledNoteBook.Match(notes, "港にいた");
        Assert.Equal(2, fromHarbor.Count);
        Assert.Contains(fromHarbor, note => note.Claim == "屋敷にいた");
    }

    [Fact]
    public void Format_ShowsBothClaimsAndStaysOutOfLegalQuestions()
    {
        var harbor = new RagCompiledNote(2, "b.txt", "午後十時の所在", "港にいた", 1);
        var notes = new[] { House, harbor };

        Assert.False(RagCompiledNotePrompt.Include(RagQueryIntent.Article, legal: true));
        Assert.True(RagCompiledNotePrompt.Include(RagQueryIntent.Overview, legal: false));

        var text = RagCompiledNotePrompt.Format([harbor], notes, japanese: true);

        Assert.Contains("屋敷にいた", text, StringComparison.Ordinal);
        Assert.Contains("港にいた", text, StringComparison.Ordinal);
        Assert.Contains("どちらとも決めない", text, StringComparison.Ordinal);
        Assert.DoesNotContain("正しいのは", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Store_IgnoresASecondWriteOfTheSameId()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var setup = conn.CreateCommand();
        setup.CommandText = """
            CREATE TABLE rag_chunks (source TEXT NOT NULL);
            CREATE TABLE rag_source_prefs (source TEXT, enabled INTEGER);
            INSERT INTO rag_chunks (source) VALUES ('a.txt');
            """;
        setup.ExecuteNonQuery();

        RagCompiledNoteStore.Insert(conn, House);
        RagCompiledNoteStore.Insert(conn, House with { Claim = "書き換え" });

        var loaded = RagCompiledNoteStore.Load(conn);
        var note = Assert.Single(loaded);
        Assert.Equal("屋敷にいた", note.Claim);
        Assert.True(RagCompiledNoteStore.SourceStillUsed(conn, "a.txt"));
        Assert.False(RagCompiledNoteStore.SourceStillUsed(conn, "消した.txt"));
    }
}
