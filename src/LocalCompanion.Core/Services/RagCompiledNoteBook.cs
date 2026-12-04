namespace LocalCompanion.Services;

/// <summary>
/// 知識ノートの受け付け。モデルの出力を検査し、完成済みの主張は残したまま、新しいノートだけを足す。
/// </summary>
internal static class RagCompiledNoteBook
{
    public const int MaxTitleChars = 60;
    public const int MaxClaimChars = 400;
    public const int MaxNotesPerSource = 4;

    public static IReadOnlyList<RagCompiledNote> Accept(
        IReadOnlyList<RagCompiledNote> existing,
        string source,
        IReadOnlyList<RagCompiledProposal> proposals)
    {
        if (string.IsNullOrWhiteSpace(source) || proposals.Count == 0)
            return [];

        var added = new List<RagCompiledNote>();
        var known = existing.ToList();
        var nextId = known.Count == 0 ? 1 : known.Max(note => note.Id) + 1;

        foreach (var proposal in proposals)
        {
            if (added.Count >= MaxNotesPerSource)
                break;

            var title = proposal.Title.Trim();
            var claim = proposal.Claim.Trim();
            if (TitleRejected(title) || claim.Length is 0 or > MaxClaimChars)
                continue;

            if (known.Any(note =>
                    note.Source == source
                    && note.Title == title
                    && note.Claim == claim))
                continue;

            long? conflict = null;
            var sameTitle = known.FirstOrDefault(note => note.Title == title && note.Claim != claim);
            if (sameTitle is not null)
                conflict = sameTitle.Id;
            else if (!string.IsNullOrWhiteSpace(proposal.ConflictsWithTitle))
            {
                var named = known.FirstOrDefault(note => note.Title == proposal.ConflictsWithTitle.Trim());
                if (named is not null)
                    conflict = named.Id;
            }

            var note = new RagCompiledNote(nextId, source, title, claim, conflict);
            nextId++;
            added.Add(note);
            known.Add(note);
        }

        return added;
    }

    public static bool TitleRejected(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return true;

        var trimmed = title.Trim();
        if (trimmed.Length is 0 or > MaxTitleChars)
            return true;
        if (trimmed.Contains('\n') || trimmed.Contains('\r'))
            return true;
        if (trimmed.Contains(".md", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains('/')
            || trimmed.Contains('\\'))
            return true;
        if (trimmed.StartsWith("以下が", StringComparison.Ordinal)
            || trimmed.StartsWith("以下は", StringComparison.Ordinal)
            || trimmed.StartsWith("抽出された", StringComparison.Ordinal)
            || trimmed.StartsWith("これが", StringComparison.Ordinal))
            return true;

        return false;
    }

    public static IReadOnlyList<RagCompiledNote> Match(
        IReadOnlyList<RagCompiledNote> notes,
        string query)
    {
        if (notes.Count == 0 || string.IsNullOrWhiteSpace(query))
            return [];

        var needles = Needles(query);
        var hits = new List<RagCompiledNote>();
        foreach (var note in notes)
        {
            var titleHit = note.Title.Length >= 4 && query.Contains(note.Title, StringComparison.Ordinal);
            var needleHit = needles.Any(needle =>
                note.Title.Contains(needle, StringComparison.Ordinal)
                || note.Claim.Contains(needle, StringComparison.Ordinal));
            if (!titleHit && !needleHit)
                continue;

            hits.Add(note);
            if (hits.Count == MaxNotesPerSource)
                break;
        }

        foreach (var hit in hits.ToList())
        {
            if (hit.ConflictsWith is not long otherId)
                continue;
            if (hits.Any(note => note.Id == otherId))
                continue;
            var other = notes.FirstOrDefault(note => note.Id == otherId);
            if (other is not null)
                hits.Add(other);
        }

        return hits;
    }

    private static List<string> Needles(string query)
    {
        var needles = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var ch in query.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is >= '\u3040' and <= '\u30ff' || ch >= '\u4e00')
            {
                current.Append(ch);
                continue;
            }

            Keep(current, needles);
        }

        Keep(current, needles);
        return needles;
    }

    private static void Keep(System.Text.StringBuilder current, List<string> needles)
    {
        if (current.Length >= 4)
            needles.Add(current.ToString());
        current.Clear();
    }
}
