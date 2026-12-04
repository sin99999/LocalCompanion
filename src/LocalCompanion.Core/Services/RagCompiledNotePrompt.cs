using System.Text;
using LocalCompanion.Models;

namespace LocalCompanion.Services;

/// <summary>
/// 質問のとき、検索した断片のあとにノートを足す。法令の原文を求める質問には出さない。
/// </summary>
internal static class RagCompiledNotePrompt
{
    public static bool Include(RagQueryIntent intent, bool legal) =>
        !legal && intent is RagQueryIntent.General or RagQueryIntent.Advisory or RagQueryIntent.Overview;

    public static string Format(
        IReadOnlyList<RagCompiledNote> matched,
        IReadOnlyList<RagCompiledNote> all,
        bool japanese)
    {
        if (matched.Count == 0)
            return "";

        var sb = new StringBuilder();
        if (japanese)
        {
            sb.AppendLine("【知識ノート】");
            sb.AppendLine("これは原資料ではありません。取り込み時に本文から分けて残した主張です。");
            sb.AppendLine("食い違う主張は並べたままです。どちらとも決めないでください。原文は上の参考資料です。");
            sb.AppendLine("ノートにも参考資料にも無いことは足さないでください。");
        }
        else
        {
            sb.AppendLine("[Knowledge notes]");
            sb.AppendLine("These are not the original documents. They are claims filed from the text at import.");
            sb.AppendLine("Conflicting claims stay side by side. Do not pick a winner. The passages above are the source.");
            sb.AppendLine("Do not add anything that is in neither the notes nor the reference materials.");
        }

        foreach (var note in matched)
        {
            sb.Append("- ").Append(note.Title).Append(": ").Append(note.Claim);
            if (note.ConflictsWith is long otherId)
            {
                var other = all.FirstOrDefault(item => item.Id == otherId);
                if (other is not null)
                    sb.Append(japanese ? "（別の主張: " : " (other claim: ")
                        .Append(other.Title)
                        .Append(": ")
                        .Append(other.Claim)
                        .Append(japanese ? "）" : ")");
            }

            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }
}
