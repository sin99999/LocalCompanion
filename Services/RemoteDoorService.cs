using System.Runtime.CompilerServices;
using LocalCompanion.Models;

namespace LocalCompanion.Services;

/// <summary>
/// スマートフォン連携（遠隔接続）の受付管理サービス。
/// 既定はオフ。オンのときだけ指定 IP とポートで認証つき HTTP/SSE 窓口を開く。
/// llama-server と VOICEVOX は 127.0.0.1 のまま維持する。
/// </summary>
public sealed class RemoteDoorService : IRemoteDoorHandler, IAsyncDisposable
{
    private readonly ChatService _chat;
    private readonly CharacterPresetService _presets;
    private readonly VoicevoxClient _voicevoxClient;
    private readonly VoicevoxSettingsStore _voicevoxSettings;
    private readonly RuntimeHealthService _health;
    private readonly AppAppearanceService _appearance;
    private readonly CharacterSelfImproveService _selfImprove;
    private readonly SemaphoreSlim _chatGate = new(1, 1);
    private readonly object _growGate = new();
    private string? _lastGrowPreset;
    private string? _lastGrowUser;
    private string? _lastGrowAssistant;
    private string? _pendingGrowId;
    private CharacterSelfImproveProposal? _pendingGrow;
    private readonly SemaphoreSlim _ttsGate = new(1, 1);
    private readonly object _hostGate = new();

    private RemoteHttpHost? _host;
    private RemoteAccessSettingsDto _activeSettings = new();
    private string? _lastError;

    public RemoteDoorService(
        ChatService chat,
        CharacterPresetService presets,
        VoicevoxClient voicevoxClient,
        VoicevoxSettingsStore voicevoxSettings,
        RuntimeHealthService health,
        AppAppearanceService appearance,
        CharacterSelfImproveService selfImprove)
    {
        _chat = chat;
        _presets = presets;
        _voicevoxClient = voicevoxClient;
        _voicevoxSettings = voicevoxSettings;
        _health = health;
        _appearance = appearance;
        _selfImprove = selfImprove;
    }

    public bool IsRunning
    {
        get
        {
            lock (_hostGate)
            {
                return _host is { IsRunning: true };
            }
        }
    }

    public string? LastError
    {
        get
        {
            lock (_hostGate)
            {
                return _lastError;
            }
        }
    }

    public string ActiveEndpoint
    {
        get
        {
            lock (_hostGate)
            {
                return _host is { IsRunning: true }
                    ? RemoteDoorPolicy.BuildEndpointUrl(_host.BoundAddress, _host.BoundPort)
                    : "";
            }
        }
    }

    public void Apply(RemoteAccessSettingsDto settings)
    {
        var normalized = RemoteAccessSettingsStore.Normalize(settings);
        RemoteHttpHost? oldHost = null;

        lock (_hostGate)
        {
            _lastError = null;
            _activeSettings = normalized.Clone();

            if (!normalized.Enabled)
            {
                oldHost = _host;
                _host = null;
            }
            else if (!RemoteDoorPolicy.IsAllowedBindAddress(normalized.BindAddress, out var bindIp) || bindIp is null)
            {
                oldHost = _host;
                _host = null;
                _lastError = "Invalid bind address.";
            }
            else if (string.IsNullOrWhiteSpace(normalized.Token) || normalized.Token.Length < RemoteDoorPolicy.MinTokenLength)
            {
                oldHost = _host;
                _host = null;
                _lastError = "Pairing token is missing.";
            }
            else if (_host is { IsRunning: true }
                     && string.Equals(_host.BoundAddress, bindIp.ToString(), StringComparison.OrdinalIgnoreCase)
                     && _host.BoundPort == normalized.Port)
            {
                // 同じアドレス・ポートのままならソケット再バインド不要でトークンだけ即座に更新する
                _host.UpdateToken(normalized.Token);
            }
            else
            {
                oldHost = _host;
                _host = null;
                oldHost?.StopListening();
                TryStartHostLocked(bindIp, normalized.Port, normalized.Token);
            }
        }

        if (oldHost is not null)
        {
            _ = DisposeHostSafeAsync(oldHost);
        }
    }

    private void TryStartHostLocked(System.Net.IPAddress bindIp, int port, string token)
    {
        var next = new RemoteHttpHost(bindIp, port, token, this);
        try
        {
            next.Start();
            _host = next;
            _lastError = null;
            StartupLog.Write($"RemoteDoor listening on port {next.BoundPort}");
        }
        catch (Exception ex)
        {
            _host = null;
            _lastError = "Failed to bind the selected address and port.";
            StartupLog.Write($"RemoteDoor start failed: {ex.GetType().Name}");
            _ = DisposeHostSafeAsync(next);
        }
    }

    public void StopOnExit()
    {
        RemoteHttpHost? oldHost;
        lock (_hostGate)
        {
            oldHost = _host;
            _host = null;
        }

        if (oldHost is not null)
        {
            try
            {
                oldHost.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(1));
            }
            catch
            {
                /* ignore during shutdown */
            }
        }
    }

    public async Task<RemoteHealthResponse> GetHealthAsync(CancellationToken ct)
    {
        RemoteAccessSettingsDto snap;
        lock (_hostGate)
        {
            snap = _activeSettings.Clone();
        }

        var presets = _presets.List().Presets;
        var vvAvailable = false;
        if (snap.AllowVoicevox)
        {
            try
            {
                var status = await _voicevoxClient.GetStatusAsync(ct);
                vvAvailable = status.Available;
            }
            catch
            {
                vvAvailable = false;
            }
        }

        var runtime = await _health.GetAsync(ct);
        return new RemoteHealthResponse(
            Status: "ok",
            App: "LocalCompanion",
            VoicevoxAvailable: vvAvailable,
            AllowVoicevox: snap.AllowVoicevox,
            AllowMemoryAndRag: snap.AllowMemoryAndRag,
            CharacterCount: presets.Count + 1,
            ImageAttachEnabled: runtime.ImageAttachEnabled);
    }

    public Task<RemoteCharactersResponse> GetCharactersAsync(CancellationToken ct)
    {
        var presets = _presets.List().Presets;
        var items = new List<RemoteCharacterItem>(presets.Count + 1)
        {
            new(CharacterPresetService.NoneSelection, "AI", IsDefault: true),
        };

        foreach (var preset in presets)
        {
            items.Add(new RemoteCharacterItem(preset.FileName, preset.Name, IsDefault: false));
        }

        return Task.FromResult(new RemoteCharactersResponse(items));
    }

    public async IAsyncEnumerable<ChatStreamChunkDto> StreamChatAsync(
        RemoteChatRequest request,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var imageRefusal = RemoteDoorImage.Refusal(request.ImageBase64, out var imageDataUrl);
        if (imageRefusal is not null)
            throw new RemoteDoorException(400, imageRefusal);

        var refusal = RemoteDoorPolicy.Refusal(
            request.Message,
            imageDataUrl is not null,
            allowPersonaUpdate: _appearance.Current.CharacterSelfImproveEnabled);
        if (refusal is not null)
            throw new RemoteDoorException(400, refusal);

        if (imageDataUrl is not null)
        {
            var runtime = await _health.GetAsync(ct);
            if (!runtime.ImageAttachEnabled)
                throw new RemoteDoorException(400, runtime.ImageAttachHint ?? "Images cannot be attached with this model.");
        }

        var registered = _presets.List().Presets;
        if (!RemoteDoorPolicy.TryValidatePresetFileName(request.PresetFileName, registered, out var presetFileName))
            throw new RemoteDoorException(400, "Unknown character preset.");

        RemoteAccessSettingsDto snap;
        lock (_hostGate)
        {
            snap = _activeSettings.Clone();
        }

        if (!await _chatGate.WaitAsync(0, ct))
            throw new RemoteDoorException(409, "LocalCompanion is already answering another remote message.");

        try
        {
            var presetKey = CharacterPresetService.ResolveSessionPresetKey(presetFileName);
            var sessionId = RemoteDoorPolicy.SessionIdFor(presetKey);
            _chat.EnsureDoorSession(sessionId, presetKey, RemoteDoorPolicy.SessionTitle);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));

            var chatReq = new ChatRequestDto(
                Message: (request.Message ?? "").Trim(),
                ImagesBase64: imageDataUrl is null ? null : [imageDataUrl],
                UseRag: snap.AllowMemoryAndRag,
                UseReasoning: request.UseReasoning,
                UseHistory: true,
                SessionId: sessionId,
                LocalDoor: true,
                UseMemory: snap.AllowMemoryAndRag,
                OverridePresetFileName: presetFileName);

            var assistant = new System.Text.StringBuilder();
            var completed = false;
            await foreach (var chunk in _chat.StreamChatAsync(chatReq, timeout.Token))
            {
                if (chunk.Type == "content" && !string.IsNullOrEmpty(chunk.Text))
                    assistant.Append(chunk.Text);
                if (chunk.Done)
                {
                    completed = true;
                    if (!string.IsNullOrWhiteSpace(chunk.Text))
                    {
                        assistant.Clear();
                        assistant.Append(chunk.Text);
                    }
                }
                yield return chunk;
            }

            if (completed)
                RememberDoorTurn(presetFileName, chatReq.Message, assistant.ToString());
        }
        finally
        {
            _chatGate.Release();
        }
    }

    public Task SaveInterruptedDoorReplyAsync(RemoteChatRequest request, string partialAssistant, CancellationToken ct)
    {
        var partial = partialAssistant.Trim();
        var hasImage = !string.IsNullOrWhiteSpace(request.ImageBase64);
        if (partial.Length == 0 || (string.IsNullOrWhiteSpace(request.Message) && !hasImage))
            return Task.CompletedTask;

        var registered = _presets.List().Presets;
        if (!RemoteDoorPolicy.TryValidatePresetFileName(request.PresetFileName, registered, out var presetFileName))
            return Task.CompletedTask;

        var presetKey = CharacterPresetService.ResolveSessionPresetKey(presetFileName);
        var sessionId = RemoteDoorPolicy.SessionIdFor(presetKey);
        _chat.EnsureDoorSession(sessionId, presetKey, RemoteDoorPolicy.SessionTitle);
        var savedMessage = string.IsNullOrWhiteSpace(request.Message) ? "（画像）" : request.Message;
        _chat.SaveInterruptedDoorReply(sessionId, presetKey, savedMessage, partial);
        return Task.CompletedTask;
    }

    public async Task<byte[]> SynthesizeTtsAsync(RemoteTtsRequest request, CancellationToken ct)
    {
        RemoteAccessSettingsDto snap;
        lock (_hostGate)
        {
            snap = _activeSettings.Clone();
        }

        if (!snap.AllowVoicevox)
            throw new RemoteDoorException(403, "VOICEVOX remote access is disabled.");

        var refusal = RemoteDoorPolicy.RefusalForTts(request.Text);
        if (refusal is not null)
            throw new RemoteDoorException(400, refusal);

        if (!await _ttsGate.WaitAsync(TimeSpan.FromSeconds(15), ct))
            throw new RemoteDoorException(503, "VOICEVOX is busy.");

        try
        {
            var settings = _voicevoxSettings.Load();
            if (request.SpeakerId is >= 0)
                settings.SpeakerId = request.SpeakerId.Value;

            var wav = await _voicevoxClient.SynthesizeAsync(request.Text.Trim(), settings, autoSpeak: false, ct);
            if (wav is null || wav.Length == 0)
                throw new RemoteDoorException(503, "VOICEVOX is not available.");

            return wav;
        }
        finally
        {
            _ttsGate.Release();
        }
    }

    public async Task<RemoteVoicevoxSpeakersResponse> GetVoicevoxSpeakersAsync(CancellationToken ct)
    {
        EnsureVoicevoxAllowed();
        var speakers = await ListRemoteSpeakersAsync(ct);
        var current = _voicevoxSettings.Load().SpeakerId;
        return new RemoteVoicevoxSpeakersResponse(current, speakers);
    }

    public async Task<RemoteVoicevoxSpeakersResponse> SetVoicevoxSpeakerAsync(
        RemoteVoicevoxSpeakerRequest request,
        CancellationToken ct)
    {
        EnsureVoicevoxAllowed();
        if (request.SpeakerId is null)
            throw new RemoteDoorException(400, "speakerId is required.");

        IReadOnlyList<VoicevoxSpeakerStyleDto> installed;
        try
        {
            installed = await _voicevoxClient.ListSpeakersAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            throw new RemoteDoorException(503, "VOICEVOX is not available.");
        }

        if (RemoteDoorPolicy.FindSpeaker(request.SpeakerId.Value, installed) is null)
            throw new RemoteDoorException(400, "Unknown speaker.");

        var settings = _voicevoxSettings.Load();
        settings.SpeakerId = request.SpeakerId.Value;
        settings.SpeakerChosenByUser = true;
        _voicevoxSettings.Save(settings);
        return new RemoteVoicevoxSpeakersResponse(request.SpeakerId.Value, MapSpeakers(installed));
    }

    public Task<RemoteCharacterGrowResponse> GetCharacterGrowAsync(CancellationToken ct)
    {
        return Task.FromResult(new RemoteCharacterGrowResponse(_appearance.Current.CharacterSelfImproveEnabled));
    }

    public Task<RemoteCharacterGrowResponse> SetCharacterGrowAsync(
        RemoteCharacterGrowRequest request,
        CancellationToken ct)
    {
        if (request.Enabled is null)
            throw new RemoteDoorException(400, "enabled is required.");

        _appearance.SetCharacterSelfImproveEnabled(request.Enabled.Value);
        return Task.FromResult(new RemoteCharacterGrowResponse(_appearance.Current.CharacterSelfImproveEnabled));
    }

    public async Task<RemoteCharacterGrowProposalResponse> ProposeCharacterGrowAsync(CancellationToken ct)
    {
        if (!_appearance.Current.CharacterSelfImproveEnabled)
            return new RemoteCharacterGrowProposalResponse(false);

        string? preset;
        string? user;
        string? assistant;
        lock (_growGate)
        {
            preset = _lastGrowPreset;
            user = _lastGrowUser;
            assistant = _lastGrowAssistant;
        }

        if (string.IsNullOrWhiteSpace(preset) || string.IsNullOrWhiteSpace(assistant))
            return new RemoteCharacterGrowProposalResponse(false);

        var recent = LoadDoorTurns(preset);
        CharacterSelfImproveProposal? proposal;
        try
        {
            proposal = await _selfImprove.TryProposeAfterReplyAsync(
                preset,
                user ?? "",
                assistant,
                ct,
                recent);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            proposal = null;
        }

        if (proposal is null)
        {
            lock (_growGate)
            {
                _pendingGrowId = null;
                _pendingGrow = null;
            }
            return new RemoteCharacterGrowProposalResponse(false);
        }

        var id = Guid.NewGuid().ToString("N");
        lock (_growGate)
        {
            _pendingGrowId = id;
            _pendingGrow = proposal;
        }

        return new RemoteCharacterGrowProposalResponse(
            true,
            id,
            proposal.CharacterName,
            proposal.Reason,
            string.IsNullOrWhiteSpace(proposal.DiffPreview) ? proposal.ProposedPersona : proposal.DiffPreview);
    }

    public Task<RemoteCharacterGrowDecideResponse> DecideCharacterGrowAsync(
        RemoteCharacterGrowDecideRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ProposalId) || request.Approve is null)
            throw new RemoteDoorException(400, "proposalId and approve are required.");

        CharacterSelfImproveProposal? pending;
        lock (_growGate)
        {
            if (!string.Equals(_pendingGrowId, request.ProposalId, StringComparison.Ordinal) || _pendingGrow is null)
                throw new RemoteDoorException(409, "The proposal is no longer pending.");
            pending = _pendingGrow;
            _pendingGrowId = null;
            _pendingGrow = null;
        }

        if (request.Approve != true)
            return Task.FromResult(new RemoteCharacterGrowDecideResponse(false));

        if (!_selfImprove.TryApplyApprovedProposal(pending))
            throw new RemoteDoorException(409, "The character settings changed before approval.");

        return Task.FromResult(new RemoteCharacterGrowDecideResponse(true));
    }

    private void RememberDoorTurn(string? presetFileName, string? userMessage, string assistantReply)
    {
        lock (_growGate)
        {
            _lastGrowPreset = presetFileName;
            _lastGrowUser = userMessage;
            _lastGrowAssistant = assistantReply;
        }
    }

    private IReadOnlyList<CharacterSelfImproveTranscript.Turn> LoadDoorTurns(string presetFileName)
    {
        var presetKey = CharacterPresetService.ResolveSessionPresetKey(presetFileName);
        var sessionId = RemoteDoorPolicy.SessionIdFor(presetKey);
        var rows = _chat.LoadSessionMessages(sessionId, 16);
        var turns = new List<CharacterSelfImproveTranscript.Turn>();
        foreach (var row in rows)
        {
            if (row.Role is not ("user" or "assistant"))
                continue;
            var text = (row.Content ?? string.Empty).Trim();
            if (text.Length == 0)
                continue;
            turns.Add(new CharacterSelfImproveTranscript.Turn(row.Role, text));
        }

        const int maxTurns = 8;
        if (turns.Count <= maxTurns)
            return turns;
        return turns.GetRange(turns.Count - maxTurns, maxTurns);
    }

    private void EnsureVoicevoxAllowed()
    {
        RemoteAccessSettingsDto snap;
        lock (_hostGate)
            snap = _activeSettings.Clone();

        if (!snap.AllowVoicevox)
            throw new RemoteDoorException(403, "VOICEVOX remote access is disabled.");
    }

    private async Task<IReadOnlyList<RemoteVoicevoxSpeakerItem>> ListRemoteSpeakersAsync(CancellationToken ct)
    {
        try
        {
            var installed = await _voicevoxClient.ListSpeakersAsync(ct);
            return MapSpeakers(installed);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (RemoteDoorException)
        {
            throw;
        }
        catch
        {
            throw new RemoteDoorException(503, "VOICEVOX is not available.");
        }
    }

    private static IReadOnlyList<RemoteVoicevoxSpeakerItem> MapSpeakers(
        IReadOnlyList<VoicevoxSpeakerStyleDto> installed)
    {
        var list = new List<RemoteVoicevoxSpeakerItem>(installed.Count);
        foreach (var style in installed)
            list.Add(new RemoteVoicevoxSpeakerItem(style.Id, style.SpeakerName, style.StyleName));
        return list;
    }

    private static async Task DisposeHostSafeAsync(RemoteHttpHost host)
    {
        try
        {
            await host.DisposeAsync();
        }
        catch
        {
            /* ignore */
        }
    }

    public async ValueTask DisposeAsync()
    {
        RemoteHttpHost? oldHost;
        lock (_hostGate)
        {
            oldHost = _host;
            _host = null;
        }

        if (oldHost is not null)
            await DisposeHostSafeAsync(oldHost);

        _chatGate.Dispose();
        _ttsGate.Dispose();
    }
}
