using System.Diagnostics;

namespace LocalCompanion.Services.LlamaNative;

internal enum LlamaDraftMaxFlag
{
    None,
    SpecNMax,
    LegacyDraftMax,
}

internal readonly record struct LlamaDraftCliSupport(
    bool CanAttachModel,
    LlamaDraftMaxFlag MaxFlag,
    bool SupportsDraftSimpleSpecType = false,
    bool SupportsNoMmprojOffload = false,
    bool SupportsLoadMode = false)
{
    internal static LlamaDraftCliSupport AssumeCurrent { get; } =
        new(true, LlamaDraftMaxFlag.SpecNMax, SupportsDraftSimpleSpecType: true, SupportsNoMmprojOffload: true, SupportsLoadMode: true);

    internal static LlamaDraftCliSupport None { get; } = new(false, LlamaDraftMaxFlag.None);

    internal string? MaxTokensArg => MaxFlag switch
    {
        LlamaDraftMaxFlag.SpecNMax => "--spec-draft-n-max",
        LlamaDraftMaxFlag.LegacyDraftMax => "--draft-max",
        _ => null,
    };
}

/// <summary>今の llama-server が下書き引数を受け付けるかだけを見る。</summary>
internal static class LlamaDraftCli
{
    internal static LlamaDraftCliSupport Probe(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return LlamaDraftCliSupport.None;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-h");

            using var proc = Process.Start(psi);
            if (proc is null)
                return LlamaDraftCliSupport.None;

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(8000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
                return LlamaDraftCliSupport.None;
            }

            var help = stdoutTask.GetAwaiter().GetResult() + "\n" + stderrTask.GetAwaiter().GetResult();
            return ParseHelp(help);
        }
        catch
        {
            return LlamaDraftCliSupport.None;
        }
    }

    internal static LlamaDraftCliSupport ParseHelp(string helpText)
    {
        if (string.IsNullOrWhiteSpace(helpText))
            return LlamaDraftCliSupport.None;

        var supportsNoMmprojOffload = HasLiveOption(helpText, "--no-mmproj-offload");
        var supportsLoadMode = HasLiveOption(helpText, "--load-mode");
        var canAttach = HasLiveOption(helpText, "--spec-draft-model")
            || HasLiveOption(helpText, "--model-draft")
            || HasLiveOption(helpText, "-md");
        if (!canAttach)
            return new LlamaDraftCliSupport(
                false,
                LlamaDraftMaxFlag.None,
                SupportsDraftSimpleSpecType: false,
                SupportsNoMmprojOffload: supportsNoMmprojOffload,
                SupportsLoadMode: supportsLoadMode);

        var supportsDraftSimple = HasLiveOption(helpText, "--spec-type")
            && helpText.Contains("draft-simple", StringComparison.OrdinalIgnoreCase);

        if (HasLiveOption(helpText, "--spec-draft-n-max"))
            return new LlamaDraftCliSupport(true, LlamaDraftMaxFlag.SpecNMax, supportsDraftSimple, supportsNoMmprojOffload, supportsLoadMode);
        if (HasLiveOption(helpText, "--draft-max"))
            return new LlamaDraftCliSupport(true, LlamaDraftMaxFlag.LegacyDraftMax, supportsDraftSimple, supportsNoMmprojOffload, supportsLoadMode);
        return new LlamaDraftCliSupport(true, LlamaDraftMaxFlag.None, supportsDraftSimple, supportsNoMmprojOffload, supportsLoadMode);
    }

    internal static bool LooksLikeCliArgRejected(string logText)
    {
        if (string.IsNullOrWhiteSpace(logText))
            return false;

        return logText.Contains("has been removed", StringComparison.OrdinalIgnoreCase)
            || logText.Contains("error while handling argument", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool RemoveDraftArgs(List<string> args)
    {
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "-md",
            "--model-draft",
            "--spec-draft-model",
            "--spec-draft-n-max",
            "--draft-max",
            "--draft-n",
            "--draft",
        };

        var removed = false;
        var i = 0;
        while (i < args.Count)
        {
            if (string.Equals(args[i], "--spec-type", StringComparison.OrdinalIgnoreCase)
                && i + 1 < args.Count
                && string.Equals(args[i + 1], "draft-simple", StringComparison.OrdinalIgnoreCase))
            {
                args.RemoveRange(i, 2);
                removed = true;
                continue;
            }

            if (!flags.Contains(args[i]))
            {
                i++;
                continue;
            }

            args.RemoveAt(i);
            if (i < args.Count)
                args.RemoveAt(i);
            removed = true;
        }

        return removed;
    }

    private static bool HasLiveOption(string help, string flag)
    {
        foreach (var line in help.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!LineDeclaresFlag(line, flag))
                continue;
            if (line.Contains("has been removed", StringComparison.OrdinalIgnoreCase))
                continue;
            return true;
        }

        return false;
    }

    private static bool LineDeclaresFlag(string line, string flag)
    {
        var text = line.TrimStart();
        if (text.Length == 0 || text[0] != '-')
            return false;

        var descStart = text.IndexOf("  ", StringComparison.Ordinal);
        while (descStart > 0 && text[descStart - 1] == ',')
        {
            var nextToken = descStart;
            while (nextToken < text.Length && text[nextToken] == ' ')
                nextToken++;
            descStart = text.IndexOf("  ", nextToken, StringComparison.Ordinal);
        }

        var names = descStart > 0 ? text[..descStart] : text;
        foreach (var part in names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var space = part.IndexOf(' ');
            var token = space > 0 ? part[..space] : part;
            if (token.Equals(flag, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
