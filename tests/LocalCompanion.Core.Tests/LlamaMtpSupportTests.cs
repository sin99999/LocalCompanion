using LocalCompanion.Services.LlamaNative;

namespace LocalCompanion.Core.Tests;

public sealed class LlamaMtpSupportTests
{
    [Theory]
    [InlineData("Huihui-Qwen3.8-27B-ablitrated-UD-IQ2_S-MTP.gguf", true)]
    [InlineData("something_mtp_q4_k.gguf", true)]
    [InlineData("gemma-4-E2B-it-Q4_0.gguf", false)]
    [InlineData("gemma-4-E4B-it-Q4_0.gguf", false)]
    [InlineData("gemma-3-26B-A4B-it-Q4_0.gguf", false)]
    [InlineData("model-SMTP.gguf", false)]
    [InlineData("", false)]
    public void LooksCapable_UsesMtpNameToken(string fileName, bool expected)
    {
        Assert.Equal(expected, LlamaMtpSupport.LooksCapable(fileName));
    }

    [Fact]
    public void ShouldEnable_NameWithoutMtp_False()
    {
        Assert.False(LlamaMtpSupport.ShouldEnable("gemma-4-E2B-it-Q4_0.gguf"));
    }

    [Fact]
    public void ShouldEnable_NameWithMtp_True()
    {
        Assert.True(LlamaMtpSupport.ShouldEnable("Huihui-Qwen3.8-27B-ablitrated-UD-IQ2_S-MTP.gguf"));
    }

    [Fact]
    public void ShouldEnable_PrefersGgufNextNPredictLayersOverFileName()
    {
        var hasMtp = new GgufModelMeta("qwen35", "gpt2", "9B", 33, NextNPredictLayers: 1, "model");
        var noMtp = new GgufModelMeta("qwen35", "gpt2", "9B", 33, NextNPredictLayers: 0, "model");

        Assert.True(LlamaMtpSupport.ShouldEnable("renamed-model.gguf", hasMtp));
        Assert.False(LlamaMtpSupport.ShouldEnable("fake-MTP-name.gguf", noMtp));
    }
}
