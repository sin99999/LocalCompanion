using System.Text.RegularExpressions;

namespace LocalCompanion.Services.LlamaNative;

internal readonly record struct RuntimeDraftInfo(
    string? DraftFileName,
    bool SpecDraftSimple,
    bool UseMtp);

/// <summary>
/// 実行中の下書きモデルと振り分け役 Julia について、質問されたときだけ短い事実メモを返す。
/// 通常の雑談では null を返し、システムプロンプトを膨らませない。
/// </summary>
internal static class RuntimeSelfInfo
{
    private static readonly string[] RuntimeCues =
    [
        "先読み",
        "下書きモデル",
        "ドラフト",
        "投機デコード",
        "投機的デコード",
        "speculative",
        "draft model",
        "draft-simple",
        "draft-mtp",
        "e2b",
        "julia",
        "ジュリア",
        "振り分け",
        "ルーティング",
    ];

    private static readonly Regex DraftPathRegex = new(
        @"(?:^|[\s:])(?:-md|--spec-draft-model|--model-draft)\s+(.+?)(?=\s+--|\s*$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    internal static bool MentionsRuntimeInternals(string? userMessage)
    {
        if (string.IsNullOrWhiteSpace(userMessage))
            return false;

        foreach (var cue in RuntimeCues)
        {
            if (userMessage.Contains(cue, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    internal static RuntimeDraftInfo ParseLastModelMarker(string? marker)
    {
        if (string.IsNullOrWhiteSpace(marker))
            return new RuntimeDraftInfo(null, false, false);

        string? tune = null;
        var useMtp = false;
        foreach (var segment in marker.Split('|'))
        {
            if (segment.StartsWith("tune=", StringComparison.OrdinalIgnoreCase))
                tune = segment[5..];
            else if (segment.Equals("mtp=1", StringComparison.OrdinalIgnoreCase))
                useMtp = true;
        }

        if (string.IsNullOrWhiteSpace(tune))
            return new RuntimeDraftInfo(null, false, useMtp);

        var match = DraftPathRegex.Match(tune);
        var draftFile = match.Success ? Path.GetFileName(match.Groups[1].Value.Trim().Trim('"')) : null;
        var specDraftSimple = tune.Contains("--spec-type draft-simple", StringComparison.OrdinalIgnoreCase);
        return new RuntimeDraftInfo(
            string.IsNullOrWhiteSpace(draftFile) ? null : draftFile,
            specDraftSimple,
            useMtp);
    }

    internal static string? TryBuildFromToolsDirectory(
        string? userMessage,
        string toolsDirectory,
        bool juliaReady,
        bool japanese)
    {
        if (!MentionsRuntimeInternals(userMessage))
            return null;

        string? marker = null;
        try
        {
            var path = Path.Combine(toolsDirectory, ".last-model");
            if (File.Exists(path))
                marker = File.ReadAllText(path).Trim();
        }
        catch
        {
            /* marker optional */
        }

        return BuildNote(userMessage, marker, juliaReady, japanese);
    }

    internal static string? BuildNote(
        string? userMessage,
        string? lastModelMarker,
        bool juliaReady,
        bool japanese)
    {
        if (!MentionsRuntimeInternals(userMessage))
            return null;

        var info = ParseLastModelMarker(lastModelMarker);
        var draftLine = FormatDraftLine(info, japanese);
        var juliaLine = FormatJuliaLine(juliaReady, japanese);
        var statsLine = japanese
            ? "- 生成速度や先読みの採用回数は会話文からは確認できません。アプリの速度表示または起動ログ・サーバーログを確認するよう案内してください。"
            : "- Token speed and draft acceptance counts are not visible inside this prompt. Direct the user to the app speed readout or startup/server logs.";

        var header = japanese ? "【このアプリの実行構成（事実）】" : "[Runtime facts for this app]";
        return string.Join("\n", header, draftLine, juliaLine, statsLine);
    }

    private static string FormatDraftLine(RuntimeDraftInfo info, bool japanese)
    {
        if (info.UseMtp)
        {
            return japanese
                ? "- 先読み（投機デコード）: draft-mtp（MTP 方式）の指定あり。"
                : "- Speculative decoding: configured with draft-mtp.";
        }

        if (info.DraftFileName is null)
        {
            return japanese
                ? "- 先読み用の下書きモデル: 起動設定では未指定です。プロンプトの工夫ではありません。"
                : "- Draft model for speculative decoding: not configured in the launch marker (this is not prompt engineering).";
        }

        if (info.SpecDraftSimple)
        {
            return japanese
                ? $"- 先読み用の下書きモデル: {info.DraftFileName}（投機デコード draft-simple 指定あり）。これはプロンプトの工夫ではなく llama-server の先読み機能です。"
                : $"- Draft model: {info.DraftFileName} (configured with --spec-type draft-simple). This is llama-server speculative decoding, not prompt engineering.";
        }

        return japanese
            ? $"- 先読み用の下書きモデル: {info.DraftFileName} は指定されていますが、--spec-type draft-simple が無いため llama-server 側で先読みが無効の可能性があります。"
            : $"- Draft model: {info.DraftFileName} is specified, but --spec-type draft-simple is missing, so speculative decoding may be inactive.";
    }

    private static string FormatJuliaLine(bool juliaReady, bool japanese)
    {
        var stateJa = juliaReady ? "準備完了" : "未起動または準備中";
        var stateEn = juliaReady ? "ready" : "not ready";
        return japanese
            ? $"- このアプリの Julia: プログラミング言語の Julia ではなく、返答前に資料検索や選別を判定する小型モデル Julia-1（ローカル別プロセス）です。現在は{stateJa}です。"
            : $"- Julia in this app: NOT the Julia programming language. It is Julia-1, a separate small local decision model that routes and filters reference notes before replying (currently {stateEn}).";
    }
}
