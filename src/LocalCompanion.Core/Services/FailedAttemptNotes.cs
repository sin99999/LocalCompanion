using System.Text;

namespace LocalCompanion.Services;

internal readonly record struct FailedAttempt(string Request, string Given, string FailedCheck);

/// <summary>通らなかった確認を、依頼・材料・確認名で残す。通った、とは書かない。</summary>
internal static class FailedAttemptNotes
{
    public const int MaxKept = 5;
    public const int MaxFieldChars = 240;
    public const string SearchCheck = "search";

    public static FailedAttempt? TryCreate(string? request, string? given, string? failedCheck)
    {
        var asked = Clean(request);
        var material = Clean(given);
        var check = Clean(failedCheck);
        if (asked is null || material is null || check is null)
            return null;

        return new FailedAttempt(asked, material, check);
    }

    public static IReadOnlyList<FailedAttempt> Add(IReadOnlyList<FailedAttempt> existing, FailedAttempt next)
    {
        var list = new List<FailedAttempt>();
        foreach (var item in existing)
        {
            if (Same(item, next))
                continue;
            list.Add(item);
        }

        list.Add(next);
        if (list.Count > MaxKept)
            list.RemoveRange(0, list.Count - MaxKept);
        return list;
    }

    public static IReadOnlyList<FailedAttempt> WithoutMatch(IReadOnlyList<FailedAttempt> existing, string? request, string? failedCheck)
    {
        var asked = Clean(request);
        var check = Clean(failedCheck);
        if (asked is null || check is null)
            return existing;

        var list = new List<FailedAttempt>(existing.Count);
        foreach (var item in existing)
        {
            if (item.Request == asked && item.FailedCheck == check)
                continue;
            list.Add(item);
        }

        return list;
    }

    public static string? FormatForPrompt(IReadOnlyList<FailedAttempt> notes, bool japanese)
    {
        if (notes.Count == 0)
            return null;

        var sb = new StringBuilder();
        sb.Append(ChatSystemPromptTexts.FailedAttemptHeader(japanese));
        foreach (var note in notes)
        {
            sb.Append('\n');
            sb.Append(ChatSystemPromptTexts.FailedAttemptLine(
                note.Request,
                note.Given,
                CheckLabel(note.FailedCheck, japanese),
                japanese));
        }

        return sb.ToString();
    }

    public static bool Same(FailedAttempt left, FailedAttempt right) =>
        left.Request == right.Request
        && left.Given == right.Given
        && left.FailedCheck == right.FailedCheck;

    private static string CheckLabel(string failedCheck, bool japanese)
    {
        if (failedCheck == SearchCheck)
            return japanese ? "検索" : "search";
        return failedCheck;
    }

    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var flat = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (flat.Length == 0)
            return null;
        if (flat.Length > MaxFieldChars)
            flat = flat[..MaxFieldChars];
        return flat;
    }
}
