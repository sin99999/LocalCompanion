using LocalCompanion.Services;

namespace LocalCompanion.Core.Tests;

public sealed class FailedAttemptNotesTests
{
    [Fact]
    public void TryCreate_BlankField_ReturnsNull()
    {
        Assert.Null(FailedAttemptNotes.TryCreate("  ", "資料", FailedAttemptNotes.SearchCheck));
        Assert.Null(FailedAttemptNotes.TryCreate("質問", "\n", FailedAttemptNotes.SearchCheck));
        Assert.Null(FailedAttemptNotes.TryCreate("質問", "資料", ""));
    }

    [Fact]
    public void Format_DoesNotClaimTheCheckPassed()
    {
        var note = FailedAttemptNotes.TryCreate("罰則は", "刑法", FailedAttemptNotes.SearchCheck);
        Assert.NotNull(note);
        var text = FailedAttemptNotes.FormatForPrompt([note.Value], japanese: true);
        Assert.NotNull(text);
        Assert.Contains("通ったとは書かない", text);
        Assert.Contains("検索", text);
        Assert.DoesNotContain("成功", text);
    }

    [Fact]
    public void Add_SameTriple_KeepsOne_AndDropsOldestPastCap()
    {
        IReadOnlyList<FailedAttempt> notes = Array.Empty<FailedAttempt>();
        var first = FailedAttemptNotes.TryCreate("一", "材料", FailedAttemptNotes.SearchCheck)!.Value;
        notes = FailedAttemptNotes.Add(notes, first);
        notes = FailedAttemptNotes.Add(notes, first);
        Assert.Single(notes);

        for (var i = 2; i <= 6; i++)
        {
            var next = FailedAttemptNotes.TryCreate(i.ToString(), "材料", FailedAttemptNotes.SearchCheck)!.Value;
            notes = FailedAttemptNotes.Add(notes, next);
        }

        Assert.Equal(FailedAttemptNotes.MaxKept, notes.Count);
        Assert.DoesNotContain(notes, note => note.Request == "一");
        Assert.Equal("6", notes[^1].Request);
    }

    [Fact]
    public void WithoutMatch_RemovesOnlyTheSameRequestAndCheck()
    {
        var kept = FailedAttemptNotes.TryCreate("残す", "材料", FailedAttemptNotes.SearchCheck)!.Value;
        var gone = FailedAttemptNotes.TryCreate("消す", "材料", FailedAttemptNotes.SearchCheck)!.Value;
        var next = FailedAttemptNotes.WithoutMatch([kept, gone], "消す", FailedAttemptNotes.SearchCheck);
        Assert.Single(next);
        Assert.Equal("残す", next[0].Request);
    }

    [Fact]
    public void Store_RemembersAndForgets_CorruptFileListsEmpty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lc-failed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new FailedAttemptStore(dir);
            var note = FailedAttemptNotes.TryCreate("質問", "資料", FailedAttemptNotes.SearchCheck)!.Value;
            store.Remember("preset", note);
            Assert.Single(store.List("preset"));

            store.ForgetMatching("preset", "質問", FailedAttemptNotes.SearchCheck);
            Assert.Empty(store.List("preset"));

            File.WriteAllText(Path.Combine(dir, "failed-attempts.json"), "{");
            Assert.Empty(store.List("preset"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
