using System.Text.Json;
using LocalCompanion.Services.LlamaNative;

namespace LocalCompanion.Core.Tests;

public sealed class LlamaChatTimingsTests
{
    [Fact]
    public void TryReadPredictedPerSecond_DirectField_ReturnsValue()
    {
        using var doc = JsonDocument.Parse("""{"timings":{"predicted_per_second":34.02}}""");
        var speed = LlamaChatTimings.TryReadPredictedPerSecond(doc.RootElement);
        Assert.Equal(34.02, speed);
    }

    [Fact]
    public void TryReadPredictedPerSecond_FromCountAndMs_Computes()
    {
        using var doc = JsonDocument.Parse("""{"timings":{"predicted_n":40,"predicted_ms":2000}}""");
        var speed = LlamaChatTimings.TryReadPredictedPerSecond(doc.RootElement);
        Assert.NotNull(speed);
        Assert.Equal(20.0, speed.Value, 3);
    }

    [Fact]
    public void TryReadPredictedPerSecond_Missing_ReturnsNull()
    {
        using var doc = JsonDocument.Parse("""{"choices":[]}""");
        Assert.Null(LlamaChatTimings.TryReadPredictedPerSecond(doc.RootElement));
    }

    [Fact]
    public void TryReadContextTokens_SumsOfficialFields()
    {
        using var doc = JsonDocument.Parse("""{"timings":{"cache_n":236,"prompt_n":1,"predicted_n":35,"predicted_per_second":52.9}}""");
        Assert.Equal(272, LlamaChatTimings.TryReadContextTokens(doc.RootElement));
    }

    [Fact]
    public void TryReadContextTokens_MissingOrNegative_ReturnsNull()
    {
        using var missing = JsonDocument.Parse("""{"timings":{"predicted_n":35}}""");
        Assert.Null(LlamaChatTimings.TryReadContextTokens(missing.RootElement));
        using var negative = JsonDocument.Parse("""{"timings":{"cache_n":-1,"prompt_n":1,"predicted_n":1}}""");
        Assert.Null(LlamaChatTimings.TryReadContextTokens(negative.RootElement));
    }

    [Fact]
    public void FormatTokPerSec_OneDecimal()
    {
        Assert.Equal("12.3", LlamaChatTimings.FormatTokPerSec(12.34));
    }

    [Fact]
    public void TryReadTurnTimings_ReadsDraftAndTokenCounts()
    {
        using var doc = JsonDocument.Parse(
            """{"timings":{"cache_n":120,"prompt_n":45,"predicted_n":80,"predicted_per_second":61.24,"draft_n":32,"draft_n_accepted":19}}""");

        var timings = LlamaChatTimings.TryReadTurnTimings(doc.RootElement);

        Assert.NotNull(timings);
        Assert.Equal(120, timings.Value.CacheTokens);
        Assert.Equal(45, timings.Value.PromptTokens);
        Assert.Equal(80, timings.Value.PredictedTokens);
        Assert.Equal(61.24, timings.Value.PredictedPerSecond);
        Assert.Equal(32, timings.Value.DraftTokens);
        Assert.Equal(19, timings.Value.DraftAcceptedTokens);
    }

    [Fact]
    public void FormatSummaryLog_IncludesAvailableFieldsOnly()
    {
        var full = new LlamaTurnTimings(120, 45, 80, 61.24, 32, 19);
        Assert.Equal(
            "chat timing ms=2410 tok_s=61.2 prompt=45 cache=120 predicted=80 draft=19/32",
            LlamaChatTimings.FormatSummaryLog(2410, full));

        var partial = new LlamaTurnTimings(null, 10, null, 20.0, null, null);
        Assert.Equal(
            "chat timing ms=500 tok_s=20.0 prompt=10",
            LlamaChatTimings.FormatSummaryLog(500, partial));

        Assert.Equal("chat timing ms=123", LlamaChatTimings.FormatSummaryLog(123, null));
    }
}
