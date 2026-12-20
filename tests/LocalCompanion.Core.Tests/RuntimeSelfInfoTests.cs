using LocalCompanion.Services.LlamaNative;

namespace LocalCompanion.Core.Tests;

/// <summary>
/// 下書きモデルや Julia を聞かれたときだけ短い事実メモを載せ、
/// 通常の雑談ではプロンプトを膨らませないことと、.last-model の解釈ミスを防ぐ。
/// </summary>
public sealed class RuntimeSelfInfoTests
{
    [Fact]
    public void BuildNote_CasualGreeting_ReturnsNull()
    {
        var note = RuntimeSelfInfo.BuildNote(
            "こんにちは？",
            @"D:\models\main.gguf||ngl=99|tune=plenty-draft:-md D:\models\draft-e2b.gguf --spec-draft-n-max 8 --spec-type draft-simple|mtp=0",
            juliaReady: true,
            japanese: true);

        Assert.Null(note);
    }

    [Fact]
    public void BuildNote_WhenDraftAndJuliaAsked_DescribesActiveDraftSimpleAndJulia1()
    {
        var note = RuntimeSelfInfo.BuildNote(
            "先読みのE2BとJuliaの判断がどう動いているか気になる",
            @"D:\models\main.gguf||ngl=99|tune=plenty-draft:-md D:\models\example-draft-E2B.gguf --spec-draft-n-max 8 --spec-type draft-simple|mtp=0",
            juliaReady: true,
            japanese: true);

        Assert.NotNull(note);
        Assert.Contains("example-draft-E2B.gguf", note);
        Assert.Contains("draft-simple", note);
        Assert.Contains("Julia-1", note);
        Assert.Contains("プログラミング言語の Julia ではなく", note);
        Assert.Contains("準備完了", note);
    }

    [Fact]
    public void ParseLastModelMarker_DetectsMissingDraftSimpleFlag()
    {
        var info = RuntimeSelfInfo.ParseLastModelMarker(
            @"D:\models\main.gguf||ngl=99|tune=plenty-draft:-md D:\models\my draft\example-E2B.gguf --spec-draft-n-max 8|mtp=0");

        Assert.Equal("example-E2B.gguf", info.DraftFileName);
        Assert.False(info.SpecDraftSimple);
        Assert.False(info.UseMtp);
    }

    [Fact]
    public void BuildNote_DraftWithoutSpecType_WarnsInactivePossibility()
    {
        var note = RuntimeSelfInfo.BuildNote(
            "先読みは動いてる？",
            @"D:\models\main.gguf||ngl=99|tune=plenty-draft:-md D:\models\example-E2B.gguf --spec-draft-n-max 8|mtp=0",
            juliaReady: false,
            japanese: true);

        Assert.NotNull(note);
        Assert.Contains("無効の可能性", note);
        Assert.Contains("未起動または準備中", note);
    }

    [Fact]
    public void BuildNote_EnglishMtp_ReportsMtpAndJulia()
    {
        var note = RuntimeSelfInfo.BuildNote(
            "How does speculative decoding and Julia work here?",
            @"D:\models\main-mtp.gguf||ngl=99|tune=plenty|mtp=1",
            juliaReady: true,
            japanese: false);

        Assert.NotNull(note);
        Assert.Contains("draft-mtp", note);
        Assert.Contains("NOT the Julia programming language", note);
        Assert.Contains("ready", note);
    }
}
