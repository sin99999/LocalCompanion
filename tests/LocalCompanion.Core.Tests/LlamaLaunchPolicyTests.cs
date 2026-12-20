using LocalCompanion.Services.LlamaNative;

namespace LocalCompanion.Core.Tests;

public sealed class LlamaLaunchPolicyTests
{
    private const string Moe26B = "gemma-4-26B-A4B-it-qat-UD-Q4_K_XL.gguf";
    private const string DenseE2B = "gemma-4-E2B-it-qat-Q4_0.gguf";

    [Fact]
    public void Build_Disabled_ReturnsOffAndNoArgs()
    {
        var decision = LlamaLaunchPolicy.Build(
            enabled: false,
            Gpu(vramGb: 24),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            []);

        Assert.Equal("off", decision.ProfileName);
        Assert.Empty(decision.ExtraArgs);

        var existing = new List<string> { "-np", "1" };
        existing.AddRange(decision.ExtraArgs);
        Assert.Equal(["-np", "1"], existing);
    }

    [Fact]
    public void Build_PlentyVramMoe_NoExtraArgs()
    {
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 24),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            []);

        Assert.Equal("plenty", decision.ProfileName);
        Assert.Empty(decision.ExtraArgs);
    }

    [Fact]
    public void Build_MidVramMoe_AddsCpuExpertsAndKvQ8()
    {
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 16),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            []);

        Assert.Equal("mid-moe-kvq8", decision.ProfileName);
        Assert.Equal(
            ["--n-cpu-moe", "8", "--load-mode", "none", "--cache-type-k", "q8_0", "--cache-type-v", "q8_0"],
            decision.ExtraArgs);
    }

    [Fact]
    public void Build_MidVramMoeWithMetaAndMmproj_ReducesCpuMoeAndOffloadsMmprojToCpu()
    {
        var meta = new GgufModelMeta("gemma4", "gemma4", "26B-A4B", BlockCount: 30, NextNPredictLayers: 0, GeneralType: "model");
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 15.93),
            "gemma-4-26B-A4B-it-qat-heretic-UD-Q4_K_XL.gguf",
            modelSizeGb: 13.27,
            modelSizeBytes: Gb(13.27),
            hasUsableGpu: true,
            [],
            mainMeta: meta,
            mmprojSizeBytes: Gb(1.11));

        Assert.Equal("mid-moe1-mmcpu-kvq8", decision.ProfileName);
        Assert.Equal(
            [
                "--n-cpu-moe", "1",
                "--load-mode", "none",
                "--no-mmproj-offload",
                "--cache-type-k", "q8_0",
                "--cache-type-v", "q8_0",
            ],
            decision.ExtraArgs);
    }

    [Fact]
    public void Build_MidVramMoeFitsWithoutCpuLayers_OmitsNCpuMoeAndLoadMode()
    {
        var meta = new GgufModelMeta("gemma4", "gemma4", "26B-A4B", BlockCount: 30, NextNPredictLayers: 0, GeneralType: "model");
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 15.93),
            "gemma-4-26B-A4B-it-abliterated.Q3_K_L.gguf",
            modelSizeGb: 12.88,
            modelSizeBytes: Gb(12.88),
            hasUsableGpu: true,
            [],
            mainMeta: meta,
            mmprojSizeBytes: Gb(1.11));

        Assert.Equal("mid-moe0-mmcpu-kvq8", decision.ProfileName);
        Assert.Equal(
            ["--no-mmproj-offload", "--cache-type-k", "q8_0", "--cache-type-v", "q8_0"],
            decision.ExtraArgs);
    }

    [Fact]
    public void Build_MidVramMoeWithoutMmprojFlagSupport_KeepsMmprojOnGpuAndCountsItsVram()
    {
        var meta = new GgufModelMeta("gemma4", "gemma4", "26B-A4B", BlockCount: 30, NextNPredictLayers: 0, GeneralType: "model");
        var cliWithoutNewFlags = new LlamaDraftCliSupport(true, LlamaDraftMaxFlag.SpecNMax, SupportsDraftSimpleSpecType: true);
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 15.93),
            "gemma-4-26B-A4B-it-qat-heretic-UD-Q4_K_XL.gguf",
            modelSizeGb: 13.27,
            modelSizeBytes: Gb(13.27),
            hasUsableGpu: true,
            [],
            draftCli: cliWithoutNewFlags,
            mainMeta: meta,
            mmprojSizeBytes: Gb(1.11));

        Assert.Equal("mid-moe4-kvq8", decision.ProfileName);
        Assert.Equal(
            ["--n-cpu-moe", "4", "--cache-type-k", "q8_0", "--cache-type-v", "q8_0"],
            decision.ExtraArgs);
    }

    [Fact]
    public void Build_MidVramMoeWhenMmprojFits_KeepsMmprojOnGpu()
    {
        var meta = new GgufModelMeta("gemma4", "gemma4", "26B-A4B", BlockCount: 30, NextNPredictLayers: 0, GeneralType: "model");
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 15.93),
            "gemma-4-26B-A4B-it-Q2.gguf",
            modelSizeGb: 10.5,
            modelSizeBytes: Gb(10.5),
            hasUsableGpu: true,
            [],
            mainMeta: meta,
            mmprojSizeBytes: Gb(1.0));

        Assert.Equal("mid-moe0-kvq8", decision.ProfileName);
        Assert.DoesNotContain("--no-mmproj-offload", decision.ExtraArgs);
        Assert.DoesNotContain("--n-cpu-moe", decision.ExtraArgs);
    }

    [Fact]
    public void Build_MidVramMoeSmaller12GbVram_DoesNotUnderOffload()
    {
        var meta = new GgufModelMeta("gemma4", "gemma4", "26B-A4B", BlockCount: 30, NextNPredictLayers: 0, GeneralType: "model");
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 12.0),
            "gemma-4-26B-A4B-it-qat-heretic-UD-Q4_K_XL.gguf",
            modelSizeGb: 13.27,
            modelSizeBytes: Gb(13.27),
            hasUsableGpu: true,
            [],
            mainMeta: meta,
            mmprojSizeBytes: Gb(1.11));

        Assert.Equal("mid-moe11-mmcpu-kvq8", decision.ProfileName);
        Assert.Contains("--no-mmproj-offload", decision.ExtraArgs);
        Assert.Contains("--load-mode", decision.ExtraArgs);
    }

    [Fact]
    public void Build_MidVramDense_NoMoeFlag()
    {
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 8),
            DenseE2B,
            modelSizeGb: 3.4,
            modelSizeBytes: Gb(3.4),
            hasUsableGpu: true,
            []);

        Assert.Equal("mid", decision.ProfileName);
        Assert.DoesNotContain("--n-cpu-moe", decision.ExtraArgs);
    }

    [Fact]
    public void Build_TightLargeMoe_KeepsExpertsOnCpu()
    {
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 8),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            []);

        Assert.Equal("tight-moe-kvq4", decision.ProfileName);
        Assert.Equal(
            ["--cpu-moe", "--load-mode", "none", "--cache-type-k", "q4_0", "--cache-type-v", "q4_0"],
            decision.ExtraArgs);
    }

    [Fact]
    public void Build_TightLargeMoeWithoutLoadModeSupport_OmitsLoadMode()
    {
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 8),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            [],
            draftCli: new LlamaDraftCliSupport(true, LlamaDraftMaxFlag.SpecNMax, SupportsDraftSimpleSpecType: true));

        Assert.Equal(
            ["--cpu-moe", "--cache-type-k", "q4_0", "--cache-type-v", "q4_0"],
            decision.ExtraArgs);
    }

    [Fact]
    public void Build_TightDense_DoesNotParkExperts()
    {
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 8),
            DenseE2B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            []);

        Assert.Equal("tight-kvq4", decision.ProfileName);
        Assert.DoesNotContain("--cpu-moe", decision.ExtraArgs);
    }

    [Fact]
    public void RemoveCpuMoeArgs_DropsBothFlags()
    {
        var args = new List<string> { "-ngl", "99", "--cpu-moe", "--n-cpu-moe", "8", "-c", "4096" };
        Assert.True(LlamaLaunchPolicy.RemoveCpuMoeArgs(args));
        Assert.Equal(["-ngl", "99", "-c", "4096"], args);
        Assert.False(LlamaLaunchPolicy.RemoveCpuMoeArgs(args));
    }

    [Fact]
    public void Build_CpuOnlyLarge_UsesKvQ4()
    {
        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Cpu(ramGb: 32),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: false,
            []);

        Assert.Equal("cpu-kvq4", decision.ProfileName);
        Assert.Equal(
            ["--cache-type-k", "q4_0", "--cache-type-v", "q4_0"],
            decision.ExtraArgs);
    }

    [Fact]
    public void Build_PlentyWithDraftCandidate_AddsDraftArgs()
    {
        var draft = new LlamaDraftCandidate(
            @"D:\models\gemma-4-E2B-it-draft.gguf",
            "gemma-4-E2B-it-draft.gguf",
            Gb(3));

        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 24),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            [draft]);

        Assert.Equal("plenty-draft", decision.ProfileName);
        Assert.Equal(
            ["-md", draft.FullPath, "--spec-draft-n-max", "8", "--spec-type", "draft-simple"],
            decision.ExtraArgs);
    }

    [Fact]
    public void Build_PlentyWithDraft_SkipsWhenCliCannotAttach()
    {
        var draft = new LlamaDraftCandidate(
            @"D:\models\gemma-4-E2B-it-draft.gguf",
            "gemma-4-E2B-it-draft.gguf",
            Gb(3));

        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 24),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            [draft],
            LlamaDraftCliSupport.None);

        Assert.Equal("plenty", decision.ProfileName);
        Assert.DoesNotContain("-md", decision.ExtraArgs);
    }

    [Fact]
    public void Build_PlentyWithDraft_LegacyCli_OmitsDraftSimpleSpecType()
    {
        var draft = new LlamaDraftCandidate(
            @"D:\models\gemma-4-E2B-it-draft.gguf",
            "gemma-4-E2B-it-draft.gguf",
            Gb(3));

        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 24),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            [draft],
            new LlamaDraftCliSupport(true, LlamaDraftMaxFlag.SpecNMax, SupportsDraftSimpleSpecType: false));

        Assert.Equal(
            ["-md", draft.FullPath, "--spec-draft-n-max", "8"],
            decision.ExtraArgs);
    }

    [Fact]
    public void Build_MtpModelWithDraft_OmitsDraftSimpleSpecType()
    {
        var draft = new LlamaDraftCandidate(
            @"D:\models\qwen-draft.gguf",
            "qwen-draft.gguf",
            Gb(1));

        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 24),
            "qwen-MTP-Q4_K_M.gguf",
            modelSizeGb: 6,
            modelSizeBytes: Gb(6),
            hasUsableGpu: true,
            [draft]);

        Assert.DoesNotContain("draft-simple", decision.ExtraArgs);
    }

    [Fact]
    public void Build_PlentyWithDraft_LegacyMaxFlag()
    {
        var draft = new LlamaDraftCandidate(
            @"D:\models\gemma-4-E2B-it-draft.gguf",
            "gemma-4-E2B-it-draft.gguf",
            Gb(3));

        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 24),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            [draft],
            new LlamaDraftCliSupport(true, LlamaDraftMaxFlag.LegacyDraftMax));

        Assert.Equal(
            ["-md", draft.FullPath, "--draft-max", "8"],
            decision.ExtraArgs);
    }

    [Fact]
    public void Build_TightIgnoresDraftEvenIfPresent()
    {
        var draft = new LlamaDraftCandidate(
            @"D:\models\gemma-4-E2B-it-draft.gguf",
            "gemma-4-E2B-it-draft.gguf",
            Gb(3));

        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 8),
            Moe26B,
            modelSizeGb: 15,
            modelSizeBytes: Gb(15),
            hasUsableGpu: true,
            [draft]);

        Assert.DoesNotContain("-md", decision.ExtraArgs);
    }

    [Fact]
    public void Build_MidVram_SkipsDraftLargerThanLeftover()
    {
        var draft = new LlamaDraftCandidate(
            @"D:\models\gemma-4-E2B-it-Q3.gguf",
            "gemma-4-E2B-it-Q3.gguf",
            Gb(2.72));

        var decision = LlamaLaunchPolicy.Build(
            enabled: true,
            Gpu(vramGb: 16),
            Moe26B,
            modelSizeGb: 13.27,
            modelSizeBytes: Gb(13.27),
            hasUsableGpu: true,
            [draft]);

        Assert.Equal("mid-moe-kvq8", decision.ProfileName);
        Assert.DoesNotContain("-md", decision.ExtraArgs);
    }

    [Fact]
    public void TryPickDraft_PrefersNameContainingDraft()
    {
        var picked = LlamaLaunchPolicy.TryPickDraft(
            Gpu(vramGb: 24),
            LlamaLaunchPolicy.VramBand.Plenty,
            hasUsableGpu: true,
            Moe26B,
            Gb(15),
            [
                new(@"D:\models\gemma-4-E2B-it-Q4_0.gguf", "gemma-4-E2B-it-Q4_0.gguf", Gb(3.2)),
                new(@"D:\models\gemma-4-E2B-it-draft.gguf", "gemma-4-E2B-it-draft.gguf", Gb(3.5)),
            ]);

        Assert.NotNull(picked);
        Assert.Equal("gemma-4-E2B-it-draft.gguf", picked.Value.FileName);
    }

    [Fact]
    public void TryPickDraft_SkipsOrdinarySmallerModelWithoutDraftMark()
    {
        var picked = LlamaLaunchPolicy.TryPickDraft(
            Gpu(vramGb: 16),
            LlamaLaunchPolicy.VramBand.Plenty,
            hasUsableGpu: true,
            "gemma-4-E4B-it-Q4_K_XL.gguf",
            Gb(3.96),
            [
                new(@"D:\models\gemma-4-E2B-it-UD-Q3_K_XL.gguf", "gemma-4-E2B-it-UD-Q3_K_XL.gguf", Gb(2.72)),
            ]);

        Assert.Null(picked);
    }

    [Fact]
    public void TryPickDraft_RejectsMismatchedGgufArchitectureOrTokenizer()
    {
        var mainMeta = new GgufModelMeta("gemma4", "gemma4", "12B", 48, 0, "model");
        var wrongArch = new GgufModelMeta("qwen35", "gemma4", "0.5B", 16, 0, "model");
        var wrongTok = new GgufModelMeta("gemma4", "gpt2", "0.5B", 16, 0, "model");

        var picked = LlamaLaunchPolicy.TryPickDraft(
            Gpu(vramGb: 24),
            LlamaLaunchPolicy.VramBand.Plenty,
            hasUsableGpu: true,
            "gemma-4-12B-it.gguf",
            Gb(7),
            [
                new(@"D:\models\gemma-4-wrong-arch-draft.gguf", "gemma-4-wrong-arch-draft.gguf", Gb(1), wrongArch),
                new(@"D:\models\gemma-4-wrong-tok-draft.gguf", "gemma-4-wrong-tok-draft.gguf", Gb(1), wrongTok),
            ],
            mainMeta);

        Assert.Null(picked);
    }

    [Fact]
    public void TryPickDraft_RejectsDraftWithMoreLayersThanMain()
    {
        var mainMeta = new GgufModelMeta("gemma4", "gemma4", "26B-A4B", 30, 0, "model");
        var deeperDraft = new GgufModelMeta("gemma4", "gemma4", "4.6B", 35, 0, "model");

        var picked = LlamaLaunchPolicy.TryPickDraft(
            Gpu(vramGb: 24),
            LlamaLaunchPolicy.VramBand.Plenty,
            hasUsableGpu: true,
            "gemma-4-26B-A4B-it.gguf",
            Gb(13),
            [
                new(@"D:\models\gemma-4-E2B-draft.gguf", "gemma-4-E2B-draft.gguf", Gb(2.7), deeperDraft),
            ],
            mainMeta);

        Assert.Null(picked);
    }

    [Fact]
    public void TryPickDraft_AllowsCompatibleGgufDraftWithDifferentFilePrefix()
    {
        var mainMeta = new GgufModelMeta("gemma4", "gemma4", "12B", 48, 0, "model");
        var draftMeta = new GgufModelMeta("gemma4", "gemma4", "0.5B", 16, 0, "model");

        var picked = LlamaLaunchPolicy.TryPickDraft(
            Gpu(vramGb: 24),
            LlamaLaunchPolicy.VramBand.Plenty,
            hasUsableGpu: true,
            "renamed-main.gguf",
            Gb(7),
            [
                new(@"D:\models\tiny-helper-draft.gguf", "tiny-helper-draft.gguf", Gb(0.5), draftMeta),
            ],
            mainMeta);

        Assert.NotNull(picked);
        Assert.Equal("tiny-helper-draft.gguf", picked.Value.FileName);
    }

    [Fact]
    public void TryPickDraft_AllowsGeneralTypeDraftWithoutDraftInFileName()
    {
        var mainMeta = new GgufModelMeta("gemma4", "gemma4", "12B", 48, 0, "model");
        var draftMeta = new GgufModelMeta("gemma4", "gemma4", "0.5B", 16, 0, "draft");

        var picked = LlamaLaunchPolicy.TryPickDraft(
            Gpu(vramGb: 24),
            LlamaLaunchPolicy.VramBand.Plenty,
            hasUsableGpu: true,
            "gemma-4-12B-it.gguf",
            Gb(7),
            [
                new(@"D:\models\gemma-4-tiny-helper.gguf", "gemma-4-tiny-helper.gguf", Gb(0.5), draftMeta),
            ],
            mainMeta);

        Assert.NotNull(picked);
        Assert.Equal("gemma-4-tiny-helper.gguf", picked.Value.FileName);
    }

    [Fact]
    public void TryPickDraft_SkipsMmprojAndOtherFamily()
    {
        var picked = LlamaLaunchPolicy.TryPickDraft(
            Gpu(vramGb: 24),
            LlamaLaunchPolicy.VramBand.Plenty,
            hasUsableGpu: true,
            Moe26B,
            Gb(15),
            [
                new(@"D:\models\gemma-4-mmproj.gguf", "gemma-4-mmproj.gguf", Gb(1)),
                new(@"D:\models\mixtral-8x7b-Q4_0.gguf", "mixtral-8x7b-Q4_0.gguf", Gb(4)),
            ]);

        Assert.Null(picked);
    }

    [Fact]
    public void ListDraftCandidates_SkipsMainFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lc-draft-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var main = Path.Combine(dir, Moe26B);
            var other = Path.Combine(dir, DenseE2B);
            File.WriteAllBytes(main, new byte[200]);
            File.WriteAllBytes(other, new byte[80]);

            var listed = LlamaLaunchPolicy.ListDraftCandidates(main, [dir]);

            Assert.Single(listed);
            Assert.Equal(DenseE2B, listed[0].FileName);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Theory]
    [InlineData(Moe26B, true)]
    [InlineData("Mixtral-8x7B-Instruct-Q4_K_M.gguf", true)]
    [InlineData("some-MoE-model.gguf", true)]
    [InlineData("Qwen3-30B-A3B-Q4_K_M.gguf", true)]
    [InlineData("Qwen3-235B-A22B-Q4.gguf", true)]
    [InlineData("gpt-oss-120b-Q4_K_M.gguf", false)]
    [InlineData(DenseE2B, false)]
    public void LooksLikeMoe_MatchesNameHints(string fileName, bool expected)
    {
        Assert.Equal(expected, LlamaLaunchPolicy.LooksLikeMoe(fileName));
    }

    [Fact]
    public void ClassifyBand_MatchesFixedThresholds()
    {
        Assert.Equal(
            LlamaLaunchPolicy.VramBand.Plenty,
            LlamaLaunchPolicy.ClassifyBand(Gpu(24), 15, hasUsableGpu: true));
        Assert.Equal(
            LlamaLaunchPolicy.VramBand.Mid,
            LlamaLaunchPolicy.ClassifyBand(Gpu(16), 15, hasUsableGpu: true));
        Assert.Equal(
            LlamaLaunchPolicy.VramBand.Tight,
            LlamaLaunchPolicy.ClassifyBand(Gpu(8), 15, hasUsableGpu: true));
        Assert.Equal(
            LlamaLaunchPolicy.VramBand.CpuOnly,
            LlamaLaunchPolicy.ClassifyBand(Cpu(32), 15, hasUsableGpu: false));
    }

    private static LlamaHardwareSnapshot Gpu(double vramGb, double ramGb = 64) =>
        new(
            IsArm64: false,
            HasNvidiaGpu: true,
            HasAmdRadeonGpu: false,
            HasQualcommAdreno: false,
            HasVulkanCapableGpu: true,
            UsesUnifiedMemory: false,
            TotalPhysicalMemoryBytes: Gb(ramGb),
            DedicatedVramBytes: Gb(vramGb));

    private static LlamaHardwareSnapshot Cpu(double ramGb) =>
        new(
            IsArm64: false,
            HasNvidiaGpu: false,
            HasAmdRadeonGpu: false,
            HasQualcommAdreno: false,
            HasVulkanCapableGpu: false,
            UsesUnifiedMemory: false,
            TotalPhysicalMemoryBytes: Gb(ramGb),
            DedicatedVramBytes: 0);

    private static long Gb(double value) => (long)(value * 1024L * 1024 * 1024);
}
