using System.Text.RegularExpressions;

namespace LocalCompanion.Services.LlamaNative;

internal readonly record struct LlamaDraftCandidate(
    string FullPath,
    string FileName,
    long SizeBytes,
    GgufModelMeta? Meta = null);

internal readonly record struct LlamaLaunchDecision(string ProfileName, IReadOnlyList<string> ExtraArgs);

/// <summary>
/// 選んだ GGUF は変えず、機械とファイル名から llama-server の追加引数だけを決める。
/// </summary>
internal static class LlamaLaunchPolicy
{
    internal const int MidCpuMoeLayers = 8;
    internal const int DraftMaxTokens = 8;
    internal const double PlentyHeadroomGb = 6;
    internal const double TightFitRatio = 0.85;
    internal const double DraftLeftoverGb = 2;
    internal const double LargeModelGb = 8;
    internal const double MediumModelGb = 3;
    internal const double MidRuntimeReserveGb = 3.0;
    internal const double EstimatedMoeWeightShare = 0.90;

    internal enum VramBand
    {
        CpuOnly,
        Tight,
        Mid,
        Plenty,
    }

    internal static LlamaLaunchDecision Build(
        bool enabled,
        LlamaHardwareSnapshot hardware,
        string modelFileName,
        double modelSizeGb,
        long modelSizeBytes,
        bool hasUsableGpu,
        IReadOnlyList<LlamaDraftCandidate> draftCandidates,
        LlamaDraftCliSupport? draftCli = null,
        GgufModelMeta? mainMeta = null,
        long mmprojSizeBytes = 0)
    {
        if (!enabled)
            return new LlamaLaunchDecision("off", []);

        var cli = draftCli ?? LlamaDraftCliSupport.AssumeCurrent;
        var band = ClassifyBand(hardware, modelSizeGb, hasUsableGpu);
        var moe = LooksLikeMoe(modelFileName) && hasUsableGpu && band is VramBand.Mid or VramBand.Tight;
        var mmprojOnCpu = ShouldKeepMmprojOnCpu(hardware, band, moe, modelSizeGb, mmprojSizeBytes, cli);
        var mmprojOnGpuGb = mmprojOnCpu ? 0 : mmprojSizeBytes / (1024.0 * 1024 * 1024);
        var cpuMoeLayers = moe && band == VramBand.Mid
            ? ChooseMidCpuMoeLayers(hardware, modelSizeGb, mainMeta, mmprojOnGpuGb)
            : 0;
        var hasCpuMoeOffload = moe && (band == VramBand.Tight || cpuMoeLayers > 0);
        var kv = ChooseKv(band, modelSizeGb);
        var draft = cli.CanAttachModel
            ? TryPickDraft(
                hardware,
                band,
                hasUsableGpu,
                modelFileName,
                modelSizeBytes,
                draftCandidates,
                mainMeta)
            : null;

        var args = new List<string>();
        if (moe && band == VramBand.Tight)
            args.Add("--cpu-moe");
        else if (moe && cpuMoeLayers > 0)
            args.AddRange(["--n-cpu-moe", cpuMoeLayers.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        if (hasCpuMoeOffload && cli.SupportsLoadMode)
            args.AddRange(["--load-mode", "none"]);
        if (mmprojOnCpu)
            args.Add("--no-mmproj-offload");
        if (kv is not null)
            args.AddRange(["--cache-type-k", kv, "--cache-type-v", kv]);
        if (draft is not null)
        {
            args.AddRange(["-md", draft.Value.FullPath]);
            if (cli.MaxTokensArg is string maxFlag)
                args.AddRange([maxFlag, DraftMaxTokens.ToString()]);
            if (cli.SupportsDraftSimpleSpecType && !LlamaMtpSupport.ShouldEnable(modelFileName, mainMeta))
                args.AddRange(["--spec-type", "draft-simple"]);
        }

        return new LlamaLaunchDecision(
            BuildProfileName(band, moe, cpuMoeLayers, mmprojOnCpu, kv, draft is not null),
            args);
    }

    internal static bool ShouldKeepMmprojOnCpu(
        LlamaHardwareSnapshot hardware,
        VramBand band,
        bool moe,
        double modelSizeGb,
        long mmprojSizeBytes,
        LlamaDraftCliSupport cli)
    {
        if (band != VramBand.Mid || !moe || mmprojSizeBytes <= 0 || !cli.SupportsNoMmprojOffload)
            return false;

        var vramGb = hardware.DedicatedVramBytes / (1024.0 * 1024 * 1024);
        var mmprojGb = mmprojSizeBytes / (1024.0 * 1024 * 1024);
        return modelSizeGb + mmprojGb + MidRuntimeReserveGb > vramGb;
    }

    internal static int ChooseMidCpuMoeLayers(
        LlamaHardwareSnapshot hardware,
        double modelSizeGb,
        GgufModelMeta? mainMeta,
        double mmprojOnGpuGb)
    {
        if (mainMeta?.BlockCount is not int blockCount || blockCount <= 0)
            return MidCpuMoeLayers;

        var vramGb = hardware.DedicatedVramBytes / (1024.0 * 1024 * 1024);
        var deficitGb = modelSizeGb + mmprojOnGpuGb + MidRuntimeReserveGb - vramGb;
        if (deficitGb <= 0)
            return 0;

        var expertGbPerLayer = modelSizeGb * EstimatedMoeWeightShare / blockCount;
        if (expertGbPerLayer <= 0)
            return MidCpuMoeLayers;

        var needed = (int)Math.Ceiling(deficitGb / expertGbPerLayer);
        return Math.Clamp(needed, 1, blockCount);
    }

    internal static VramBand ClassifyBand(LlamaHardwareSnapshot hardware, double modelSizeGb, bool hasUsableGpu)
    {
        if (!hasUsableGpu)
            return VramBand.CpuOnly;

        var vramGb = hardware.DedicatedVramBytes / (1024.0 * 1024 * 1024);
        if (vramGb < modelSizeGb * TightFitRatio)
            return VramBand.Tight;
        if (vramGb < modelSizeGb + PlentyHeadroomGb)
            return VramBand.Mid;
        return VramBand.Plenty;
    }

    internal static bool LooksLikeMoe(string modelFileName)
    {
        if (string.IsNullOrWhiteSpace(modelFileName))
            return false;

        return modelFileName.Contains("MoE", StringComparison.OrdinalIgnoreCase)
            || modelFileName.Contains("mixtral", StringComparison.OrdinalIgnoreCase)
            || ActiveExpertMark.IsMatch(modelFileName);
    }

    internal static bool RemoveCpuMoeArgs(List<string> args)
    {
        var removed = false;
        var i = 0;
        while (i < args.Count)
        {
            if (string.Equals(args[i], "--cpu-moe", StringComparison.OrdinalIgnoreCase))
            {
                args.RemoveAt(i);
                removed = true;
                continue;
            }

            if (string.Equals(args[i], "--n-cpu-moe", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count)
            {
                args.RemoveRange(i, 2);
                removed = true;
                continue;
            }

            i++;
        }

        return removed;
    }

    private static readonly Regex ActiveExpertMark = new(
        @"(?:^|[^a-z0-9])a\d+b(?:[^a-z0-9]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    internal static string? ChooseKv(VramBand band, double modelSizeGb)
    {
        switch (band)
        {
            case VramBand.Plenty:
                return null;
            case VramBand.Mid:
                return modelSizeGb >= LargeModelGb ? "q8_0" : null;
            case VramBand.Tight:
                return modelSizeGb >= 12 ? "q4_0" : "q8_0";
            case VramBand.CpuOnly:
                if (modelSizeGb >= LargeModelGb)
                    return "q4_0";
                if (modelSizeGb >= MediumModelGb)
                    return "q8_0";
                return null;
            default:
                return null;
        }
    }

    internal static LlamaDraftCandidate? TryPickDraft(
        LlamaHardwareSnapshot hardware,
        VramBand band,
        bool hasUsableGpu,
        string mainFileName,
        long mainSizeBytes,
        IReadOnlyList<LlamaDraftCandidate> candidates,
        GgufModelMeta? mainMeta = null)
    {
        if (!hasUsableGpu || candidates.Count == 0)
            return null;
        if (band is VramBand.CpuOnly or VramBand.Tight)
            return null;
        if (!HasDraftHeadroom(hardware, mainSizeBytes))
            return null;

        LlamaDraftCandidate? picked = null;
        foreach (var item in candidates)
        {
            if (LooksLikeMmproj(item.FileName))
                continue;
            if (item.SizeBytes <= 0 || item.SizeBytes >= mainSizeBytes)
                continue;
            if (!IsMarkedDraft(item))
                continue;
            if (!AreDraftMetaCompatible(mainFileName, mainMeta, item))
                continue;
            if (!DraftFitsLeftover(hardware, mainSizeBytes, item.SizeBytes))
                continue;

            if (picked is null || item.SizeBytes < picked.Value.SizeBytes)
                picked = item;
        }

        return picked;
    }

    private static bool IsMarkedDraft(LlamaDraftCandidate item) =>
        item.FileName.Contains("draft", StringComparison.OrdinalIgnoreCase)
        || (item.Meta?.GeneralType?.Contains("draft", StringComparison.OrdinalIgnoreCase) == true);

    private static bool AreDraftMetaCompatible(
        string mainFileName,
        GgufModelMeta? mainMeta,
        LlamaDraftCandidate candidate)
    {
        if (mainMeta?.Architecture is { Length: > 0 } mainArch
            && candidate.Meta?.Architecture is { Length: > 0 } draftArch)
        {
            if (!string.Equals(mainArch, draftArch, StringComparison.OrdinalIgnoreCase))
                return false;
            if (mainMeta.TokenizerModel is { Length: > 0 } mainTok
                && candidate.Meta.TokenizerModel is { Length: > 0 } draftTok
                && !string.Equals(mainTok, draftTok, StringComparison.OrdinalIgnoreCase))
                return false;
            if (mainMeta.BlockCount is > 0 && candidate.Meta.BlockCount is > 0
                && candidate.Meta.BlockCount > mainMeta.BlockCount)
                return false;
            return true;
        }

        var family = FamilyKey(mainFileName);
        return !string.IsNullOrEmpty(family)
            && FamilyKey(candidate.FileName).Equals(family, StringComparison.Ordinal);
    }

    internal static IReadOnlyList<LlamaDraftCandidate> ListDraftCandidates(
        string mainModelPath,
        IEnumerable<string> modelFolders)
    {
        var result = new List<LlamaDraftCandidate>();
        string mainFull;
        try
        {
            mainFull = Path.GetFullPath(mainModelPath);
        }
        catch
        {
            return result;
        }

        foreach (var folder in modelFolders)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                continue;

            string[] files;
            try
            {
                files = Directory.GetFiles(folder, "*.gguf");
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                string full;
                try
                {
                    full = Path.GetFullPath(file);
                }
                catch
                {
                    continue;
                }

                if (string.Equals(full, mainFull, StringComparison.OrdinalIgnoreCase))
                    continue;

                long size;
                try
                {
                    size = new FileInfo(full).Length;
                }
                catch
                {
                    continue;
                }

                result.Add(new LlamaDraftCandidate(
                    full,
                    Path.GetFileName(full),
                    size,
                    GgufHeaderReader.TryRead(full)));
            }
        }

        return result;
    }

    internal static string FamilyKey(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        if (name.Contains("gemma-4", StringComparison.Ordinal))
            return "gemma-4";
        if (name.Contains("mixtral", StringComparison.Ordinal))
            return "mixtral";
        if (name.Contains("qwen2.5", StringComparison.Ordinal))
            return "qwen2.5";
        if (name.Contains("qwen2", StringComparison.Ordinal))
            return "qwen2";
        if (name.Contains("llama-3", StringComparison.Ordinal))
            return "llama-3";

        var parts = name.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && !IsQuantPart(parts[0]) && !IsQuantPart(parts[1]))
            return parts[0] + "-" + parts[1];
        return parts.Length > 0 ? parts[0] : name;
    }

    internal static bool LooksLikeMmproj(string fileName) =>
        fileName.Contains("mmproj", StringComparison.OrdinalIgnoreCase);

    private static bool HasDraftHeadroom(LlamaHardwareSnapshot hardware, long mainSizeBytes)
    {
        var mainGb = mainSizeBytes / (1024.0 * 1024 * 1024);
        var vramGb = hardware.DedicatedVramBytes / (1024.0 * 1024 * 1024);
        if (vramGb - mainGb >= DraftLeftoverGb)
            return true;

        if (!hardware.UsesUnifiedMemory)
            return false;

        var ramGb = hardware.TotalPhysicalMemoryBytes / (1024.0 * 1024 * 1024);
        return ramGb - mainGb >= PlentyHeadroomGb;
    }

    /// <summary>本モデルのあとに下書き本体が載る余白があるか（閾値だけの判定ではない）。</summary>
    internal static bool DraftFitsLeftover(
        LlamaHardwareSnapshot hardware,
        long mainSizeBytes,
        long draftSizeBytes)
    {
        var mainGb = mainSizeBytes / (1024.0 * 1024 * 1024);
        var draftGb = draftSizeBytes / (1024.0 * 1024 * 1024);
        var vramGb = hardware.DedicatedVramBytes / (1024.0 * 1024 * 1024);
        if (vramGb - mainGb >= draftGb + DraftLeftoverGb)
            return true;

        if (!hardware.UsesUnifiedMemory)
            return false;

        var ramGb = hardware.TotalPhysicalMemoryBytes / (1024.0 * 1024 * 1024);
        return ramGb - mainGb >= draftGb + PlentyHeadroomGb;
    }

    private static bool IsQuantPart(string part) =>
        part.StartsWith("q", StringComparison.Ordinal)
        || part.StartsWith("iq", StringComparison.Ordinal)
        || part.StartsWith("ud", StringComparison.Ordinal)
        || part is "qat" or "k" or "xl";

    private static string BuildProfileName(VramBand band, bool moe, int cpuMoeLayers, bool mmprojOnCpu, string? kv, bool draft)
    {
        var parts = new List<string> { BandName(band) };
        if (moe)
        {
            parts.Add(band == VramBand.Mid && cpuMoeLayers != MidCpuMoeLayers
                ? "moe" + cpuMoeLayers.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "moe");
        }
        if (mmprojOnCpu)
            parts.Add("mmcpu");
        if (kv is "q8_0")
            parts.Add("kvq8");
        else if (kv is "q4_0")
            parts.Add("kvq4");
        if (draft)
            parts.Add("draft");
        return string.Join("-", parts);
    }

    private static string BandName(VramBand band) => band switch
    {
        VramBand.CpuOnly => "cpu",
        VramBand.Tight => "tight",
        VramBand.Mid => "mid",
        VramBand.Plenty => "plenty",
        _ => "cpu",
    };
}
