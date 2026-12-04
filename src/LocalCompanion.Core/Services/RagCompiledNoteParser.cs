namespace LocalCompanion.Services;

/// <summary>モデルの返答から主張を切り出す。題の検査は <see cref="RagCompiledNoteBook"/> が行う。</summary>
internal static class RagCompiledNoteParser
{
    public static IReadOnlyList<RagCompiledProposal> Parse(string? reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
            return [];

        var blocks = reply.Split("---", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var list = new List<RagCompiledProposal>();
        foreach (var block in blocks)
        {
            string? title = null;
            string? claim = null;
            string? conflicts = null;
            foreach (var raw in block.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("TITLE:", StringComparison.OrdinalIgnoreCase))
                    title = line["TITLE:".Length..].Trim();
                else if (line.StartsWith("CLAIM:", StringComparison.OrdinalIgnoreCase))
                    claim = line["CLAIM:".Length..].Trim();
                else if (line.StartsWith("CONFLICTS:", StringComparison.OrdinalIgnoreCase))
                    conflicts = line["CONFLICTS:".Length..].Trim();
            }

            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(claim))
                continue;
            if (IsNone(conflicts))
                conflicts = null;

            list.Add(new RagCompiledProposal(title, claim, conflicts));
            if (list.Count == RagCompiledNoteBook.MaxNotesPerSource)
                break;
        }

        return list;
    }

    private static bool IsNone(string? conflicts) =>
        string.IsNullOrWhiteSpace(conflicts)
        || conflicts.Equals("NONE", StringComparison.OrdinalIgnoreCase)
        || conflicts.Equals("なし", StringComparison.Ordinal);
}
