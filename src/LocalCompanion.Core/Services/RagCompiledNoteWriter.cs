namespace LocalCompanion.Services;

/// <summary>
/// 1資料につき1回、ローカル LLM に主張を出させる。検索中には呼ばない。
/// ネットへ取りに行く指示は出さない。
/// </summary>
internal sealed class RagCompiledNoteWriter
{
    public const int MaxSourceChars = 4000;
    public const int MinSourceChars = 80;

    private readonly LlamaServerClient _llama;

    public RagCompiledNoteWriter(LlamaServerClient llama) => _llama = llama;

    public async Task<IReadOnlyList<RagCompiledProposal>> TryProposeAsync(
        string text,
        IReadOnlyList<RagCompiledNote> existing,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length < MinSourceChars)
            return [];

        var clipped = text.Trim();
        if (clipped.Length > MaxSourceChars)
            clipped = clipped[..MaxSourceChars];

        var titles = string.Join(
            "\n",
            existing.Select(note => note.Title).Distinct(StringComparer.Ordinal).Take(30));
        if (titles.Length == 0)
            titles = "（まだ無い）";

        string reply;
        try
        {
            reply = await _llama.ChatAsync(
                [
                    new ChatTurn("system", """
                        渡された資料の本文から、本文に書いてある主張を最大4件出す。
                        本文に無いことは書かない。どちらが正しいかは決めない。
                        既存の題と食い違うときだけ、その題を CONFLICTS に書く。無ければ NONE。
                        題は60字以内。前置き（以下が、抽出された）やファイル名は書かない。
                        出力は次の形だけ。件のあいだは ---
                        TITLE: （題）
                        CLAIM: （本文にある主張を1文）
                        CONFLICTS: NONE または既存の題
                        """),
                    new ChatTurn("user", "既存の題:\n" + titles + "\n\n資料:\n" + clipped),
                ],
                temperature: 0.1,
                topP: 0.9,
                topK: 40,
                maxTokens: 500,
                useReasoning: false,
                ct: ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return [];
        }

        return RagCompiledNoteParser.Parse(reply);
    }
}
