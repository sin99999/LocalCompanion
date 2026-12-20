using System.Diagnostics;
using LocalCompanion.Localization;
using LocalCompanion.Services;

namespace LocalCompanion.Services.LlamaNative;

/// <summary>PowerShell を使わず llama-server を起動する。</summary>
public static class LlamaServerNativeHost
{
    /// <summary>Gemma の思考に使う上限。リクエストの生成枠は、この分のあとに返事が残るように足す。</summary>
    internal const int GemmaReasoningBudgetTokens = 4096;
    public static int EnsureAndStart(AppPaths paths)
    {
        var root = paths.Root;
        var settings = LlamaInstallConfig.Load(root);
        var modelsDir = paths.ModelsDirectory;

        var exe = LlamaCppInstaller.EnsureInstalled(root);
        if (exe is null)
            return 4;

        var bootstrap = DefaultModelDownloader.TryBootstrap(root);

        var dataDir = AppPaths.ResolveUserDataDirectory(settings.DataDirectory);
        var extraFolders = ModelLibrarySettings.EnumerateModelFolders(modelsDir, dataDir)
            .Where(d => !string.Equals(d, modelsDir, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var resolved = MmprojSupport.ResolveModelPaths(
            root, modelsDir, null, null, settings.ModelGgufPath, settings.MmprojGgufPath, extraFolders);

        if (resolved.ModelPath is null)
        {
            NativeLog.WriteKey("Startup.NoChatGguf");
            // 3=ダウンロード失敗、1=モデルなし（スキップしてチャットには進まない）
            return bootstrap == DefaultModelDownloader.BootstrapResult.Failed ? 3 : 1;
        }

        var modelPath = resolved.ModelPath;
        var modelFileName = Path.GetFileName(modelPath);
        MmprojSupport.TryEnsureKnownMmproj(root, modelFileName, modelPath);
        resolved = MmprojSupport.ResolveModelPaths(
            root, modelsDir, modelPath, resolved.MmprojPath, null, null, extraFolders);

        if (resolved.ModelPath is null)
        {
            NativeLog.WriteKey("Startup.NoChatGguf");
            return bootstrap == DefaultModelDownloader.BootstrapResult.Failed ? 3 : 1;
        }

        modelPath = resolved.ModelPath;
        var mmprojPath = resolved.MmprojPath;

        var modelInfo = new FileInfo(modelPath);
        var modelSizeBytes = modelInfo.Length;
        var modelSizeGb = modelSizeBytes / (1024.0 * 1024 * 1024);
        var hasMmproj = !string.IsNullOrEmpty(mmprojPath) && File.Exists(mmprojPath);

        // 最終的な -c は起動済み判定（.last-ctx 比較）より前に確定させる
        var requestedContext = settings.ContextLength;
        var context = LlamaContextPolicy.CapForModel(requestedContext, modelSizeGb, hasMmproj);
        if (context != requestedContext)
            NativeLog.WriteKeyLogOnly("Startup.ContextCapped", context, requestedContext);

        var hasUsableGpu = LlamaCppInstaller.HasUsableGpuDevice(root);
        SystemMemoryGuard.EnsureCanRunModelOrThrow(modelPath, mmprojPath, context, hasUsableGpu);

        if (settings.GpuLayers > 0 && !hasUsableGpu)
            NativeLog.WriteKey("Startup.GpuLayersNoDevice");

        var port = settings.Port;
        var toolsDir = paths.ToolsDirectory;
        Directory.CreateDirectory(toolsDir);

        var ctxMarker = Path.Combine(toolsDir, ".last-ctx");
        var modelMarker = Path.Combine(toolsDir, ".last-model");
        var managedMarker = LlamaManagedMarker.ResolvePath(toolsDir);
        var configuredGpuLayers = hasUsableGpu ? Math.Max(0, settings.GpuLayers) : 0;
        var modelFolders = extraFolders.Prepend(modelsDir).ToList();
        var mainMeta = GgufHeaderReader.TryRead(modelPath);
        if (mainMeta is not null)
        {
            StartupLog.Write(
                $"gguf meta arch={mainMeta.Architecture ?? "?"} layers={mainMeta.BlockCount?.ToString() ?? "?"} mtp={mainMeta.NextNPredictLayers?.ToString() ?? "0"}");
        }
        var mmprojSizeBytes = hasMmproj && mmprojPath is not null ? new FileInfo(mmprojPath).Length : 0L;
        var draftCandidates = LlamaLaunchPolicy.ListDraftCandidates(modelPath, modelFolders);
        var draftCli = LlamaDraftCli.Probe(exe);
        var launchDecision = LlamaLaunchPolicy.Build(
            settings.AutoLaunchTune,
            LlamaHardwareProfile.Current,
            Path.GetFileName(modelPath),
            modelSizeGb,
            modelSizeBytes,
            hasUsableGpu,
            draftCandidates,
            draftCli,
            mainMeta,
            mmprojSizeBytes);
        if (settings.AutoLaunchTune)
            NativeLog.WriteKeyLogOnly("Startup.LaunchTune", launchDecision.ProfileName);
        if (settings.AutoLaunchTune && !launchDecision.ExtraArgs.Contains("-md"))
        {
            var wantedDraft = LlamaLaunchPolicy.Build(
                true,
                LlamaHardwareProfile.Current,
                Path.GetFileName(modelPath),
                modelSizeGb,
                modelSizeBytes,
                hasUsableGpu,
                draftCandidates,
                LlamaDraftCliSupport.AssumeCurrent,
                mainMeta,
                mmprojSizeBytes);
            if (wantedDraft.ExtraArgs.Contains("-md"))
                NativeLog.WriteKeyLogOnly("Startup.DraftSkippedCli");
        }

        var useDraftMtp = LlamaMtpSupport.ShouldEnable(Path.GetFileName(modelPath), mainMeta);
        var modelKey = modelPath.ToLowerInvariant()
            + "|" + (mmprojPath ?? "").ToLowerInvariant()
            + "|ngl=" + configuredGpuLayers
            + "|tune=" + (settings.AutoLaunchTune
                ? launchDecision.ProfileName + ":" + string.Join(" ", launchDecision.ExtraArgs)
                : "off")
            + "|mtp=" + (useDraftMtp ? "1" : "0");

        if (LlamaServerHealth.IsModelReady(port))
        {
            var lastCtx = ReadIntMarker(ctxMarker);
            var lastModel = ReadStringMarker(modelMarker);
            var configMatches = lastCtx == context && lastModel == modelKey;

            // 自前 PID が生きているときだけ「起動済み」とみなす（他人の /v1/models を横取りしない）
            if (configMatches && ManagedLlamaProcess.IsTrackedLlamaAlive(toolsDir))
            {
                SetManagedFlag(managedMarker);
                NativeLog.WriteKey("Startup.LlamaAlreadyRunning", null, context);
                return ChatReady(paths);
            }

            // PID 紛失時: 管理マーカーあり＋llama-server が1つだけなら再キャプチャ
            if (configMatches
                && LlamaManagedMarker.IsActiveInToolsDir(toolsDir)
                && TryCaptureManagedPid(toolsDir)
                && ManagedLlamaProcess.IsTrackedLlamaAlive(toolsDir))
            {
                SetManagedFlag(managedMarker);
                NativeLog.WriteKey("Startup.LlamaAlreadyRunning", null, context);
                return ChatReady(paths);
            }

            if (LlamaManagedMarker.IsActiveInToolsDir(toolsDir) || ManagedLlamaProcess.TryReadPid(toolsDir) is not null)
            {
                NativeLog.WriteKey("Startup.LlamaRestart");
                StopLlamaProcesses(toolsDir);
                if (LlamaServerHealth.IsModelReady(port))
                {
                    NativeLog.WriteKey("Startup.PortInUseForeign");
                    return 2;
                }
            }
            else
            {
                NativeLog.WriteKey("Startup.PortInUseForeign");
                return 2;
            }
        }

        var extraArgs = new List<string>();
        if (modelSizeGb >= LlamaContextPolicy.LargeModelGbThreshold && hasMmproj)
        {
            extraArgs.AddRange(["-np", "1", "--fit", "on", "--fit-target", "2048"]);
        }
        else if (modelSizeGb >= LlamaContextPolicy.LargeModelGbThreshold)
        {
            extraArgs.AddRange(["-np", "1"]);
        }

        extraArgs.AddRange(launchDecision.ExtraArgs);
        LlamaSpecTypeArgs.AppendDraftMtp(extraArgs, useDraftMtp);

        var modelBase = Path.GetFileName(modelPath);
        var args = new List<string>
        {
            "-m", modelPath,
            "--host", "127.0.0.1",
            "--port", port.ToString(),
            "-c", context.ToString(),
            "-ngl", settings.GpuLayers.ToString(),
            "--jinja",
            "--embeddings",
            "--pooling", "last",
            "--reasoning", "auto",
            "--reasoning-format", "deepseek",
        };
        if (modelBase.Contains("E2B", StringComparison.OrdinalIgnoreCase)
            || modelBase.Contains("26B", StringComparison.OrdinalIgnoreCase)
            || modelBase.Contains("gemma-4", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(["--reasoning-budget", GemmaReasoningBudgetTokens.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        }
        args.AddRange(extraArgs);
        if (hasMmproj && mmprojPath is not null)
            args.AddRange(["--mmproj", mmprojPath]);

        var logFile = Path.Combine(toolsDir, "llama-server.log");
        var errLog = logFile + ".err";
        var waitSec = Math.Clamp(context / 64, 180, 600);
        var gpuLayerAttempts = LlamaGpuLayerPolicy.BuildLayerAttempts(configuredGpuLayers, hasUsableGpu);
        var droppedDraftArgs = false;
        var droppedMoeArgs = false;
        for (var attemptIndex = 0; attemptIndex < gpuLayerAttempts.Count; attemptIndex++)
        {
            // 終了要求後の GPU 再試行で llama-server を再スポーンしない
            if (AppBootstrap.IsExitRequested)
            {
                NativeLog.WriteKeyLogOnly("Startup.LlamaAbortedOnExit");
                return 4;
            }

            var gpuLayers = gpuLayerAttempts[attemptIndex];
            if (gpuLayers != configuredGpuLayers)
                NativeLog.WriteKey("Startup.GpuLayersRetry", null, gpuLayers);

            SetGpuLayers(args, gpuLayers);
            var pid = StartLlamaProcess(exe, args, Path.GetDirectoryName(exe)!, logFile);
            if (pid is int startedPid)
                ManagedLlamaProcess.WritePid(toolsDir, startedPid);
            // 起動待ち中にアプリが終了しても停止対象になるよう、先に管理マーカーを立てる
            SetManagedFlag(managedMarker);

            var deadline = DateTime.UtcNow.AddSeconds(waitSec);
            var started = DateTime.UtcNow;
            NativeLog.WriteKey("Startup.LlamaWaiting", null, waitSec);
            NativeLog.WriteKey("Startup.LlamaLoadingModel", 5, 5);
            while (DateTime.UtcNow < deadline)
            {
                if (AppBootstrap.IsExitRequested)
                {
                    NativeLog.WriteKeyLogOnly("Startup.LlamaAbortedOnExit");
                    StopLlamaProcesses(toolsDir, waitAfterKill: false);
                    return 4;
                }

                if (LlamaServerHealth.IsModelReady(port))
                {
                    // Ready 応答があっても、記録した自前 PID が生きていなければ他人のサーバ
                    if (!ManagedLlamaProcess.IsTrackedLlamaAlive(toolsDir))
                    {
                        NativeLog.WriteKey("Startup.LlamaProcessExited");
                        if (attemptIndex + 1 < gpuLayerAttempts.Count)
                            break;

                        TailLog(logFile);
                        return 4;
                    }

                    WriteMarker(ctxMarker, context.ToString());
                    WriteMarker(modelMarker, modelKey);
                    SetManagedFlag(managedMarker);
                    NativeLog.WriteKey("Startup.LlamaReady", 100);
                    return ChatReady(paths);
                }

                if (!ManagedLlamaProcess.IsTrackedLlamaAlive(toolsDir))
                {
                    NativeLog.WriteKey("Startup.LlamaProcessExited");
                    if (!droppedDraftArgs && TryDropDraftAfterCliReject(args, errLog))
                    {
                        droppedDraftArgs = true;
                        NativeLog.WriteKeyLogOnly("Startup.DraftDroppedBadArg");
                        StopLlamaProcesses(toolsDir);
                        attemptIndex--;
                        break;
                    }

                    if (!droppedMoeArgs && TryDropMoeAfterCliReject(args, errLog))
                    {
                        droppedMoeArgs = true;
                        NativeLog.WriteKeyLogOnly("Startup.MoeDroppedBadArg");
                        StopLlamaProcesses(toolsDir);
                        attemptIndex--;
                        break;
                    }

                    if (attemptIndex + 1 < gpuLayerAttempts.Count)
                        break;

                    TailLog(logFile);
                    return 4;
                }

                var elapsed = (DateTime.UtcNow - started).TotalSeconds;
                var fraction = Math.Min(1.0, elapsed / waitSec);
                var pct = 5 + fraction * 90;
                NativeLog.WriteKey("Startup.LlamaLoadingModel", pct, (int)pct);
                Thread.Sleep(500);
            }

            if (attemptIndex + 1 < gpuLayerAttempts.Count)
            {
                if (AppBootstrap.IsExitRequested)
                {
                    NativeLog.WriteKeyLogOnly("Startup.LlamaAbortedOnExit");
                    return 4;
                }

                StopLlamaProcesses(toolsDir);
                continue;
            }

            NativeLog.WriteKey("Startup.LlamaTimeout", null, waitSec);
            TailLog(logFile);
            return 4;
        }

        return 4;
    }

    private static bool TryDropDraftAfterCliReject(List<string> args, string errLog)
    {
        Thread.Sleep(300);
        var text = ReadQuiet(errLog);
        if (!LlamaDraftCli.LooksLikeCliArgRejected(text))
            return false;
        return LlamaDraftCli.RemoveDraftArgs(args);
    }

    private static bool TryDropMoeAfterCliReject(List<string> args, string errLog)
    {
        if (!LlamaDraftCli.LooksLikeCliArgRejected(ReadQuiet(errLog)))
            return false;
        return LlamaLaunchPolicy.RemoveCpuMoeArgs(args);
    }

    private const long MaxLlamaLogBytes = 2L * 1024 * 1024;

    private static string ReadQuiet(string path)
    {
        try
        {
            if (!File.Exists(path))
                return "";
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs, System.Text.Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch
        {
            return "";
        }
    }

    private static void SetGpuLayers(List<string> args, int gpuLayers)
    {
        var index = args.FindIndex(a => string.Equals(a, "-ngl", StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && index + 1 < args.Count)
        {
            args[index + 1] = gpuLayers.ToString();
            return;
        }

        args.AddRange(["-ngl", gpuLayers.ToString()]);
    }

    private static int? StartLlamaProcess(string exe, List<string> args, string workDir, string logFile)
    {
        var errLog = logFile + ".err";
        try { if (File.Exists(logFile)) File.Delete(logFile); } catch { /* ignore */ }
        try { if (File.Exists(errLog)) File.Delete(errLog); } catch { /* ignore */ }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = workDir,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            var proc = Process.Start(psi);
            if (proc is null)
                throw new InvalidOperationException("Process.Start returned null");

            ChildProcessJob.Assign(proc);

            _ = Task.Run(() => PumpStreamToFileAsync(proc.StandardOutput, logFile));
            _ = Task.Run(() => PumpStreamToFileAsync(proc.StandardError, errLog));
            return proc.Id;
        }
        catch
        {
            /* fallback */
        }

        var joined = string.Join(" ", args.Select(Quote));
        var fallback = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = joined,
            WorkingDirectory = workDir,
            CreateNoWindow = true,
            UseShellExecute = false,
        };
        var fallbackProc = Process.Start(fallback);
        if (fallbackProc is not null)
            ChildProcessJob.Assign(fallbackProc);
        return fallbackProc?.Id;
    }

    private static string Quote(string arg) =>
        arg.Contains(' ') || arg.Contains('"') ? "\"" + arg.Replace("\"", "\\\"") + "\"" : arg;

    /// <summary>会話役が起動できたときだけ、Laya の取得を裏で始める。</summary>
    private static int ChatReady(AppPaths paths)
    {
        LayaSidecar.Kick(paths);
        return 0;
    }

    /// <param name="waitAfterKill">再起動前は true（ポート解放待ち）。アプリ終了時は false で UI をブロックしない。</param>
    /// <param name="requireMarker">false なら記録 PID のみでも停止する（アプリ終了時）。</param>
    internal static void StopLlamaProcesses(string toolsDir, bool waitAfterKill = true, bool requireMarker = true)
        => ManagedLlamaProcess.StopManaged(toolsDir, waitAfterKill, requireMarker);

    /// <summary>記録済み PID が生きているか。外来の llama-server は乗っ取らない。</summary>
    private static bool TryCaptureManagedPid(string toolsDir)
    {
        if (ManagedLlamaProcess.TryReadPid(toolsDir) is not null)
            return ManagedLlamaProcess.IsTrackedLlamaAlive(toolsDir);

        // 名前が llama-server の単一プロセスを自前扱いにすると、他アプリの推論を止める事故になる
        return false;
    }

    private static void SetManagedFlag(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, "1");
        LlamaManagedMarker.RemoveLegacyMarkers(dir!);
    }

    private static int ReadIntMarker(string path)
    {
        if (!File.Exists(path))
            return 0;
        return int.TryParse(File.ReadAllText(path).Trim(), out var v) ? v : 0;
    }

    private static string ReadStringMarker(string path) =>
        File.Exists(path) ? File.ReadAllText(path).Trim() : "";

    private static void WriteMarker(string path, string value)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, value);
    }

    private static void TailLog(string logFile)
    {
        var content = ReadQuiet(logFile);
        if (string.IsNullOrEmpty(content))
            return;
        try
        {
            var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines.TakeLast(15))
                NativeLog.Write(line);
        }
        catch { /* ignore */ }
    }

    private static async Task PumpStreamToFileAsync(StreamReader reader, string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            using var writer = new StreamWriter(fs, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
            long written = 0;
            var truncated = false;

            while (true)
            {
                var line = await reader.ReadLineAsync().ConfigureAwait(false);
                if (line is null)
                    break;
                if (truncated)
                    continue;

                var lineBytes = System.Text.Encoding.UTF8.GetByteCount(line) + 2L;
                if (written + lineBytes > MaxLlamaLogBytes)
                {
                    await writer.WriteLineAsync("... [log truncated]").ConfigureAwait(false);
                    truncated = true;
                    continue;
                }

                await writer.WriteLineAsync(line).ConfigureAwait(false);
                written += lineBytes;
            }
        }
        catch
        {
            /* ignore log pump failures */
        }
    }
}
