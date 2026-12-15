using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using LocalCompanion.Localization;
using LocalCompanion.Models;
using LocalCompanion.Services;
using Xunit;

namespace LocalCompanion.Core.Tests;

public sealed class RemoteDoorPolicyTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("100.127.255.254", true)]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.8", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.255.254", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("100.63.255.254", false)]
    [InlineData("100.128.0.1", false)]
    [InlineData("172.15.0.1", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("localhost", false)]
    [InlineData("::1", false)]
    [InlineData("", false)]
    public void IsAllowedBindAddress_EnforcesSafeAddresses(string address, bool expected)
    {
        var ok = RemoteDoorPolicy.IsAllowedBindAddress(address, out var parsed);
        Assert.Equal(expected, ok);
        Assert.Equal(expected, parsed is not null);
    }

    [Fact]
    public void CharacterListUsesBothNamesAndDefaultPresetIsAccepted()
    {
        var json = JsonSerializer.Serialize(new RemoteCharactersResponse(new[]
        {
            new RemoteCharacterItem("", "AI", true),
            new RemoteCharacterItem("akari.json", "アカリ", false),
        }));
        Assert.Contains("\"fileName\":\"__none__\"", json, StringComparison.Ordinal);
        Assert.Contains("\"presetFileName\":\"\"", json, StringComparison.Ordinal);
        Assert.Contains("\"fileName\":\"akari.json\"", json, StringComparison.Ordinal);
        Assert.Contains("\"presetFileName\":\"akari.json\"", json, StringComparison.Ordinal);

        Assert.True(RemoteDoorPolicy.TryValidatePresetFileName("__none__", Array.Empty<CharacterPresetInfo>(), out var none));
        Assert.Equal(CharacterPresetService.NoneSelection, none);
        Assert.True(RemoteDoorPolicy.TryValidatePresetFileName("  ", Array.Empty<CharacterPresetInfo>(), out var blank));
        Assert.Equal(CharacterPresetService.NoneSelection, blank);
        Assert.False(RemoteDoorPolicy.TryValidatePresetFileName("missing.json", Array.Empty<CharacterPresetInfo>(), out _));
    }

    [Fact]
    public void Refusal_BlocksDangerousAndInvalidMessages()
    {
        Assert.NotNull(RemoteDoorPolicy.Refusal(""));
        Assert.NotNull(RemoteDoorPolicy.Refusal("   "));
        Assert.NotNull(RemoteDoorPolicy.Refusal(new string('a', RemoteDoorPolicy.MaxMessageChars + 1)));
        Assert.NotNull(RemoteDoorPolicy.Refusal("この内容をデスクトップにメモ.txtで保存して"));
        Assert.NotNull(RemoteDoorPolicy.Refusal("キャラクター設定の口調を変更して保存して"));
        Assert.Null(RemoteDoorPolicy.Refusal("キャラクター設定の口調を変更して保存して", allowPersonaUpdate: true));
        Assert.Null(RemoteDoorPolicy.Refusal("こんにちは、今日の天気はどう？"));
        Assert.Null(RemoteDoorPolicy.Refusal("", hasImage: true));
        Assert.Null(RemoteDoorPolicy.Refusal("   ", hasImage: true));
    }

    [Fact]
    public void DoorImage_AcceptsJpegAndRejectsGarbage()
    {
        var jpeg = Convert.ToBase64String(new byte[] { 0xFF, 0xD8, 0xFF, 0x01 });
        Assert.Null(RemoteDoorImage.Refusal(jpeg, out var dataUrl));
        Assert.StartsWith("data:image/jpeg;base64,", dataUrl);

        Assert.Equal("The image is not valid base64.", RemoteDoorImage.Refusal("@@@@", out _));
        Assert.Equal("The image type is not supported.", RemoteDoorImage.Refusal(Convert.ToBase64String("hello"u8.ToArray()), out _));
        var huge = new byte[RemoteDoorPolicy.MaxChatImageBytes + 1];
        huge[0] = 0xFF;
        huge[1] = 0xD8;
        huge[2] = 0xFF;
        Assert.Equal("The image is too large.", RemoteDoorImage.Refusal(Convert.ToBase64String(huge), out _));
    }

    [Fact]
    public void TryValidatePresetFileName_BlocksTraversalAndUnknown()
    {
        var registered = new[]
        {
            new CharacterPresetInfo("akari.json", "アカリ"),
            new CharacterPresetInfo("minato.json", "ミナト"),
        };

        Assert.True(RemoteDoorPolicy.TryValidatePresetFileName(null, registered, out var def));
        Assert.Equal(CharacterPresetService.NoneSelection, def);

        Assert.True(RemoteDoorPolicy.TryValidatePresetFileName("AKARI.JSON", registered, out var matched));
        Assert.Equal("akari.json", matched);

        Assert.False(RemoteDoorPolicy.TryValidatePresetFileName("../akari.json", registered, out _));
        Assert.False(RemoteDoorPolicy.TryValidatePresetFileName("sub/akari.json", registered, out _));
        Assert.False(RemoteDoorPolicy.TryValidatePresetFileName("unknown.json", registered, out _));
    }

    [Fact]
    public void VerifyBearerHeader_RequiresMatchingLongToken()
    {
        var token = RemoteDoorPolicy.GenerateToken();
        Assert.True(token.Length >= RemoteDoorPolicy.MinTokenLength);
        Assert.True(RemoteDoorPolicy.VerifyBearerHeader($"Bearer {token}", token));
        Assert.False(RemoteDoorPolicy.VerifyBearerHeader($"Bearer {token}x", token));
        Assert.False(RemoteDoorPolicy.VerifyBearerHeader($"Basic {token}", token));
        Assert.False(RemoteDoorPolicy.VerifyBearerHeader(null, token));
        Assert.False(RemoteDoorPolicy.VerifyBearerHeader("Bearer short", "short"));
    }

    [Fact]
    public void FindSpeaker_AcceptsOnlyAnInstalledId()
    {
        var installed = new[]
        {
            new VoicevoxSpeakerStyleDto(3, "ずんだもん", "ノーマル"),
            new VoicevoxSpeakerStyleDto(1, "四国めたん", "あまあま"),
        };

        var picked = RemoteDoorPolicy.FindSpeaker(1, installed);
        Assert.NotNull(picked);
        Assert.Equal("四国めたん", picked!.SpeakerName);
        Assert.Equal("あまあま", picked.StyleName);
        Assert.Null(RemoteDoorPolicy.FindSpeaker(9, installed));
        Assert.Null(RemoteDoorPolicy.FindSpeaker(-1, installed));
        Assert.Null(RemoteDoorPolicy.FindSpeaker(3, Array.Empty<VoicevoxSpeakerStyleDto>()));
    }
}

public sealed class RemoteAccessSettingsStoreTests
{
    [Fact]
    public void SaveAndLoad_EncryptsWithDpapiAndNormalizesUnsafeBind()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lc-remote-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new RemoteAccessSettingsStore(dir);
            var initial = store.Load();
            Assert.False(initial.Enabled);
            Assert.Equal("127.0.0.1", initial.BindAddress);
            Assert.Equal(8787, initial.Port);
            Assert.Equal("", initial.Token);

            var saved = store.Save(new RemoteAccessSettingsDto
            {
                Enabled = true,
                BindAddress = "0.0.0.0", // 危険アドレスは 127.0.0.1 に落ちる
                Port = 8789,
                Token = "",
                AllowMemoryAndRag = true,
                AllowVoicevox = false,
            });

            Assert.True(saved.Enabled);
            Assert.Equal("127.0.0.1", saved.BindAddress);
            Assert.Equal(8789, saved.Port);
            Assert.True(saved.Token.Length >= RemoteDoorPolicy.MinTokenLength);

            // ディスク上の生データに平文トークンが含まれないこと
            var rawBytes = File.ReadAllBytes(store.FilePath);
            var rawUtf8 = Encoding.UTF8.GetString(rawBytes);
            Assert.DoesNotContain(saved.Token, rawUtf8, StringComparison.Ordinal);

            var reloaded = store.Load();
            Assert.True(reloaded.Enabled);
            Assert.Equal(saved.Token, reloaded.Token);
            Assert.Equal(8789, reloaded.Port);
            Assert.True(reloaded.AllowMemoryAndRag);
            Assert.False(reloaded.AllowVoicevox);

            // 破損時は安全既定値に戻る
            File.WriteAllBytes(store.FilePath, new byte[] { 1, 2, 3, 4, 5 });
            var recovered = store.Load();
            Assert.False(recovered.Enabled);
            Assert.Equal("127.0.0.1", recovered.BindAddress);
            Assert.Equal("", recovered.Token);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void UserDataBackup_ExcludesRemoteAccessSecrets()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lc-backup-sec-" + Guid.NewGuid().ToString("N"));
        var zipPath = Path.Combine(Path.GetTempPath(), "lc-backup-sec-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "app-settings.json"), "{}");
            File.WriteAllBytes(Path.Combine(dir, RemoteAccessSettingsStore.FileName), new byte[] { 9, 8, 7 });
            File.WriteAllText(Path.Combine(dir, "remote-access.json"), "{\"token\":\"secret\"}");
            File.WriteAllText(Path.Combine(dir, ".env"), "SECRET=12345678");

            var count = UserDataBackup.ExportToZip(dir, zipPath);
            Assert.Equal(1, count);

            using var archive = ZipFile.OpenRead(zipPath);
            var names = archive.Entries.Select(e => e.FullName).ToArray();
            Assert.Contains("app-settings.json", names);
            Assert.DoesNotContain(RemoteAccessSettingsStore.FileName, names);
            Assert.DoesNotContain("remote-access.json", names);
            Assert.DoesNotContain(".env", names);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
            if (File.Exists(zipPath))
                File.Delete(zipPath);
        }
    }
}

public sealed class RemoteHttpHostTests
{
    private sealed class FakeRemoteHandler : IRemoteDoorHandler
    {
        public bool VoicevoxEnabled { get; set; } = true;
        public string? LastPreset { get; private set; }
        public string? LastImage { get; private set; }
        public int ChatCalls { get; private set; }

        public Task<RemoteHealthResponse> GetHealthAsync(CancellationToken ct) =>
            Task.FromResult(new RemoteHealthResponse("ok", "LocalCompanion", true, VoicevoxEnabled, false, 2));

        public Task<RemoteCharactersResponse> GetCharactersAsync(CancellationToken ct) =>
            Task.FromResult(new RemoteCharactersResponse(new[]
            {
                new RemoteCharacterItem("", "AI", true),
                new RemoteCharacterItem("akari.json", "アカリ", false),
            }));

        public bool HoldAfterFirstChunk { get; set; }
        public string? InterruptedReply { get; private set; }
        public TaskCompletionSource<bool> CancelSeen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async IAsyncEnumerable<ChatStreamChunkDto> StreamChatAsync(
            RemoteChatRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            ChatCalls++;
            LastPreset = request.PresetFileName;
            LastImage = request.ImageBase64;
            await Task.Yield();
            yield return new ChatStreamChunkDto("content", "こん");
            if (HoldAfterFirstChunk)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    CancelSeen.TrySetResult(true);
                    yield break;
                }
            }
            yield return new ChatStreamChunkDto("content", "にちは");
            yield return new ChatStreamChunkDto("done", "こんにちは", CharacterName: "アカリ", Done: true);
        }

        public Task SaveInterruptedDoorReplyAsync(RemoteChatRequest request, string partialAssistant, CancellationToken ct)
        {
            InterruptedReply = partialAssistant;
            return Task.CompletedTask;
        }

        public Task<byte[]> SynthesizeTtsAsync(RemoteTtsRequest request, CancellationToken ct)
        {
            if (!VoicevoxEnabled)
                throw new RemoteDoorException(403, "VOICEVOX remote access is disabled.");
            return Task.FromResult(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0 });
        }

        public int SpeakerId { get; private set; } = 3;

        public Task<RemoteVoicevoxSpeakersResponse> GetVoicevoxSpeakersAsync(CancellationToken ct)
        {
            if (!VoicevoxEnabled)
                throw new RemoteDoorException(403, "VOICEVOX remote access is disabled.");
            return Task.FromResult(SpeakerResponse());
        }

        public Task<RemoteVoicevoxSpeakersResponse> SetVoicevoxSpeakerAsync(
            RemoteVoicevoxSpeakerRequest request,
            CancellationToken ct)
        {
            if (!VoicevoxEnabled)
                throw new RemoteDoorException(403, "VOICEVOX remote access is disabled.");
            if (request.SpeakerId is not 3 and not 1)
                throw new RemoteDoorException(400, "Unknown speaker.");
            SpeakerId = request.SpeakerId.Value;
            return Task.FromResult(SpeakerResponse());
        }

        public bool CharacterGrowEnabled { get; private set; }

        public Task<RemoteCharacterGrowResponse> GetCharacterGrowAsync(CancellationToken ct) =>
            Task.FromResult(new RemoteCharacterGrowResponse(CharacterGrowEnabled));

        public Task<RemoteCharacterGrowResponse> SetCharacterGrowAsync(
            RemoteCharacterGrowRequest request,
            CancellationToken ct)
        {
            if (request.Enabled is null)
                throw new RemoteDoorException(400, "enabled is required.");
            CharacterGrowEnabled = request.Enabled.Value;
            return Task.FromResult(new RemoteCharacterGrowResponse(CharacterGrowEnabled));
        }

        public string? PendingProposalId { get; private set; }
        public bool LastApprove { get; private set; }
        public bool GrowApplied { get; private set; }

        public Task<RemoteCharacterGrowProposalResponse> ProposeCharacterGrowAsync(CancellationToken ct)
        {
            if (!CharacterGrowEnabled)
                return Task.FromResult(new RemoteCharacterGrowProposalResponse(false));

            PendingProposalId = "grow-1";
            return Task.FromResult(new RemoteCharacterGrowProposalResponse(
                true,
                PendingProposalId,
                "アカリ",
                "口調を少し直す",
                "変更後: 明るく話す"));
        }

        public Task<RemoteCharacterGrowDecideResponse> DecideCharacterGrowAsync(
            RemoteCharacterGrowDecideRequest request,
            CancellationToken ct)
        {
            if (request.ProposalId != PendingProposalId)
                throw new RemoteDoorException(409, "The proposal is no longer pending.");
            LastApprove = request.Approve == true;
            GrowApplied = LastApprove;
            PendingProposalId = null;
            return Task.FromResult(new RemoteCharacterGrowDecideResponse(GrowApplied));
        }

        private RemoteVoicevoxSpeakersResponse SpeakerResponse() =>
            new(SpeakerId, new[]
            {
                new RemoteVoicevoxSpeakerItem(3, "ずんだもん", "ノーマル"),
                new RemoteVoicevoxSpeakerItem(1, "四国めたん", "あまあま"),
            });
    }

    [Fact]
    public async Task Host_EnforcesAuth_StreamsChat_AndSynthesizesTts()
    {
        var token = RemoteDoorPolicy.GenerateToken();
        var handler = new FakeRemoteHandler();
        await using var host = new RemoteHttpHost(IPAddress.Loopback, 0, token, handler);
        host.Start();

        var baseUrl = $"http://127.0.0.1:{host.BoundPort}";
        using var http = new HttpClient();

        // 1. 認証なし -> 401
        using (var noAuth = await http.GetAsync($"{baseUrl}/api/remote/health"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noAuth.StatusCode);
        }

        // 2. 偽トークン -> 401
        using (var badReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/remote/health"))
        {
            badReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token-12345678901234567890");
            using var badResp = await http.SendAsync(badReq);
            Assert.Equal(HttpStatusCode.Unauthorized, badResp.StatusCode);
        }

        // 3. 正しい認証で health / characters / unknown path
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using (var healthResp = await http.GetAsync($"{baseUrl}/api/remote/health"))
        {
            Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
            Assert.Contains("nosniff", healthResp.Headers.GetValues("X-Content-Type-Options"));
            var body = await healthResp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
            Assert.Equal(2, doc.RootElement.GetProperty("characterCount").GetInt32());
            Assert.False(doc.RootElement.GetProperty("imageAttachEnabled").GetBoolean());
        }

        using (var charsResp = await http.GetAsync($"{baseUrl}/api/remote/characters"))
        {
            Assert.Equal(HttpStatusCode.OK, charsResp.StatusCode);
            var body = await charsResp.Content.ReadAsStringAsync();
            Assert.Contains("akari.json", body);
        }

        using (var unknownResp = await http.GetAsync($"{baseUrl}/v1/models"))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknownResp.StatusCode);
        }

        // 4. ファイル保存依頼 -> 400 でハンドラ呼び出し前に遮断
        using (var exportContent = new StringContent(
                   JsonSerializer.Serialize(new { message = "デスクトップにtest.txtを保存して" }),
                   Encoding.UTF8,
                   "application/json"))
        using (var exportResp = await http.PostAsync($"{baseUrl}/api/remote/chat/stream", exportContent))
        {
            Assert.Equal(HttpStatusCode.BadRequest, exportResp.StatusCode);
            Assert.Equal(0, handler.ChatCalls);
        }

        // 5. 正常チャット SSE
        using (var chatContent = new StringContent(
                   JsonSerializer.Serialize(new { message = "こんにちは", presetFileName = "akari.json" }),
                   Encoding.UTF8,
                   "application/json"))
        using (var chatResp = await http.PostAsync($"{baseUrl}/api/remote/chat/stream", chatContent))
        {
            Assert.Equal(HttpStatusCode.OK, chatResp.StatusCode);
            Assert.Equal("text/event-stream", chatResp.Content.Headers.ContentType?.MediaType);
            var sse = await chatResp.Content.ReadAsStringAsync();
            Assert.Contains("\"type\":\"content\"", sse);
            Assert.Contains("\"text\":\"こん\"", sse);
            Assert.Contains("\"type\":\"done\"", sse);
            Assert.Equal("akari.json", handler.LastPreset);
        }

        var jpeg = Convert.ToBase64String(new byte[] { 0xFF, 0xD8, 0xFF, 0x02 });
        using (var imageContent = new StringContent(
                   JsonSerializer.Serialize(new { message = "", imageBase64 = jpeg }),
                   Encoding.UTF8,
                   "application/json"))
        using (var imageResp = await http.PostAsync($"{baseUrl}/api/remote/chat/stream", imageContent))
        {
            Assert.Equal(HttpStatusCode.OK, imageResp.StatusCode);
            Assert.StartsWith("data:image/jpeg;base64,", handler.LastImage);
        }

        // 6. TTS 正常 -> WAV
        using (var ttsContent = new StringContent(
                   JsonSerializer.Serialize(new { text = "テストです" }),
                   Encoding.UTF8,
                   "application/json"))
        using (var ttsResp = await http.PostAsync($"{baseUrl}/api/remote/tts", ttsContent))
        {
            Assert.Equal(HttpStatusCode.OK, ttsResp.StatusCode);
            Assert.Equal("audio/wav", ttsResp.Content.Headers.ContentType?.MediaType);
            var wav = await ttsResp.Content.ReadAsByteArrayAsync();
            Assert.Equal((byte)'R', wav[0]);
            Assert.Equal((byte)'I', wav[1]);
        }

        // 7. VOICEVOX 無効時 -> 403
        handler.VoicevoxEnabled = false;
        using (var ttsContent = new StringContent(
                   JsonSerializer.Serialize(new { text = "テストです" }),
                   Encoding.UTF8,
                   "application/json"))
        using (var ttsResp = await http.PostAsync($"{baseUrl}/api/remote/tts", ttsContent))
        {
            Assert.Equal(HttpStatusCode.Forbidden, ttsResp.StatusCode);
        }

        // 8. 64KB 超過 -> 413
        var huge = new string('x', RemoteDoorPolicy.MaxRequestBodyBytes + 100);
        using (var hugeContent = new StringContent(huge, Encoding.UTF8, "application/json"))
        using (var hugeResp = await http.PostAsync($"{baseUrl}/api/remote/chat/stream", hugeContent))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, hugeResp.StatusCode);
        }

        // 9. トークン無停止更新 -> 旧トークン 401、新トークン 200
        var rotated = RemoteDoorPolicy.GenerateToken();
        host.UpdateToken(rotated);
        using (var staleResp = await http.GetAsync($"{baseUrl}/api/remote/health"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, staleResp.StatusCode);
        }

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotated);
        using (var freshResp = await http.GetAsync($"{baseUrl}/api/remote/health"))
        {
            Assert.Equal(HttpStatusCode.OK, freshResp.StatusCode);
        }

        // 10. StopListening 直後に同一ポートへ別ホストを即再バインドできる
        var boundPort = host.BoundPort;
        host.StopListening();
        await using var host2 = new RemoteHttpHost(IPAddress.Loopback, boundPort, rotated, handler);
        host2.Start();
        Assert.Equal(boundPort, host2.BoundPort);
        using (var reboundResp = await http.GetAsync($"{baseUrl}/api/remote/health"))
        {
            Assert.Equal(HttpStatusCode.OK, reboundResp.StatusCode);
        }
    }

    [Fact]
    public async Task Host_SlowUnauthenticatedReads_DoNotBlockAuthenticatedHealth()
    {
        var token = RemoteDoorPolicy.GenerateToken();
        var handler = new FakeRemoteHandler();
        await using var host = new RemoteHttpHost(IPAddress.Loopback, 0, token, handler);
        host.Start();

        var held = new List<TcpClient>();
        try
        {
            for (var i = 0; i < 8; i++)
            {
                var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, host.BoundPort);
                var partial = Encoding.ASCII.GetBytes("GET /api/remote/health HTTP/1.1\r\nHost: 127.0.0.1\r\n");
                await client.GetStream().WriteAsync(partial);
                held.Add(client);
            }

            await Task.Delay(300);

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var health = await http.GetAsync($"http://127.0.0.1:{host.BoundPort}/api/remote/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        }
        finally
        {
            foreach (var client in held)
                client.Dispose();
        }
    }

    [Fact]
    public async Task Host_ClientClose_CancelsTheSlowReplyAndKeepsTheSentText()
    {
        var token = RemoteDoorPolicy.GenerateToken();
        var handler = new FakeRemoteHandler { HoldAfterFirstChunk = true };
        await using var host = new RemoteHttpHost(IPAddress.Loopback, 0, token, handler);
        host.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, host.BoundPort);
        var body = """{"message":"こんにちは","presetFileName":"__none__","useReasoning":false}""";
        var head =
            "POST /api/remote/chat/stream HTTP/1.1\r\n" +
            "Host: 127.0.0.1\r\n" +
            $"Authorization: Bearer {token}\r\n" +
            "Content-Type: application/json\r\n" +
            $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n" +
            "Connection: close\r\n\r\n" +
            body;
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(head));

        var buffer = new byte[4096];
        var got = new StringBuilder();
        var readDeadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < readDeadline && !got.ToString().Contains("こん", StringComparison.Ordinal))
        {
            if (!stream.DataAvailable)
            {
                await Task.Delay(20);
                continue;
            }
            var n = await stream.ReadAsync(buffer);
            if (n == 0)
                break;
            got.Append(Encoding.UTF8.GetString(buffer, 0, n));
        }

        Assert.Contains("こん", got.ToString(), StringComparison.Ordinal);
        client.Close();

        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (handler.InterruptedReply is null && DateTime.UtcNow < deadline)
            await Task.Delay(20);

        Assert.Equal("こん", handler.InterruptedReply);
        Assert.True(handler.CancelSeen.Task.IsCompletedSuccessfully);
    }

    [Fact]
    public void RemoteSettingsLocalizationKeysExistInAllTenLanguages()
    {
        var keys = new[]
        {
            "Settings.Remote.Enabled",
            "Settings.Remote.Hint",
            "Settings.Remote.DetailsHeader",
            "Settings.Remote.BindAddress",
            "Settings.Remote.BindKind.Loopback",
            "Settings.Remote.BindKind.Vpn",
            "Settings.Remote.BindKind.Lan",
            "Settings.Remote.RefreshAddresses",
            "Settings.Remote.Port",
            "Settings.Remote.Token",
            "Settings.Remote.ShowToken",
            "Settings.Remote.HideToken",
            "Settings.Remote.RegenerateToken",
            "Settings.Remote.CopyPairing",
            "Settings.Remote.QrCaption",
            "Settings.Remote.LoopbackWarning",
            "Settings.Remote.AllowMemoryAndRag",
            "Settings.Remote.AllowVoicevox",
            "Settings.Remote.Limits",
            "Settings.Remote.FirewallNeeded",
            "Settings.Remote.FirewallAllow",
            "Settings.Remote.StatusStopped",
            "Settings.Remote.StatusListening",
            "Settings.Remote.StatusError",
        };

        foreach (var language in AppLanguages.All)
        {
            var table = LocalizationResources.For(language);
            foreach (var key in keys)
            {
                Assert.True(table.TryGetValue(key, out var text), $"Missing {key} in {language}");
                Assert.False(string.IsNullOrWhiteSpace(text), $"Blank {key} in {language}");
            }

            Assert.Contains("{0}", table["Settings.Remote.StatusListening"], StringComparison.Ordinal);
            Assert.Contains("{0}", table["Settings.Remote.FirewallNeeded"], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PairingPayloadUsesEndpointAndHidesLoopbackFromPhones()
    {
        var token = new string('a', RemoteDoorPolicy.MinTokenLength);
        var json = RemoteDoorPolicy.FormatPairingPayload("192.168.1.20", 8787, token);
        Assert.Contains("\"endpoint\":\"http://192.168.1.20:8787\"", json, StringComparison.Ordinal);
        Assert.Contains("\"url\":\"http://192.168.1.20:8787\"", json, StringComparison.Ordinal);
        Assert.Contains(token, json, StringComparison.Ordinal);

        Assert.False(RemoteDoorPolicy.IsPhoneReachableBind("127.0.0.1"));
        Assert.True(RemoteDoorPolicy.IsPhoneReachableBind("192.168.1.20"));
        Assert.True(RemoteDoorPolicy.IsPhoneReachableBind("100.64.1.8"));
        Assert.False(RemoteDoorPolicy.IsPhoneReachableBind("8.8.8.8"));
        Assert.False(RemoteDoorPolicy.IsPhoneReachableBind("0.0.0.0"));
    }

    [Fact]
    public void PairingQrStaysHiddenUntilTheTokenIsRevealed()
    {
        var token = new string('b', RemoteDoorPolicy.MinTokenLength);
        Assert.False(RemoteDoorPolicy.CanExposePairingQr(false, "192.168.1.20", token));
        Assert.True(RemoteDoorPolicy.CanExposePairingQr(true, "192.168.1.20", token));
        Assert.False(RemoteDoorPolicy.CanExposePairingQr(true, "127.0.0.1", token));
        Assert.False(RemoteDoorPolicy.CanExposePairingQr(true, "192.168.1.20", "short"));
        Assert.False(RemoteDoorPolicy.CanCopyRemoteSecret(false, token));
        Assert.True(RemoteDoorPolicy.CanCopyRemoteSecret(true, token));
        Assert.False(RemoteDoorPolicy.CanCopyRemoteSecret(true, "short"));
    }

    [Fact]
    public void DoorTurnSaveGate_ClaimsOncePerTurn()
    {
        var gate = new DoorTurnSaveGate();
        Assert.False(gate.TryClaim());
        gate.Begin();
        Assert.True(gate.TryClaim());
        Assert.False(gate.TryClaim());
        gate.Begin();
        Assert.True(gate.TryClaim());
    }

    [Fact]
    public async Task Host_ChangesOnlyTheInstalledVoicevoxSpeaker()
    {
        var token = RemoteDoorPolicy.GenerateToken();
        var handler = new FakeRemoteHandler();
        await using var host = new RemoteHttpHost(IPAddress.Loopback, 0, token, handler);
        host.Start();

        var baseUrl = $"http://127.0.0.1:{host.BoundPort}";
        using var http = new HttpClient();

        using (var noAuth = await http.GetAsync($"{baseUrl}/api/remote/voicevox/speakers"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noAuth.StatusCode);
        }

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using (var listResp = await http.GetAsync($"{baseUrl}/api/remote/voicevox/speakers"))
        {
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var body = await listResp.Content.ReadAsStringAsync();
            Assert.Contains("ずんだもん", body);
            Assert.Contains("\"speakerId\":3", body);
        }

        using var missing = new StringContent("{}", Encoding.UTF8, "application/json");
        using (var missingResp = await http.PostAsync($"{baseUrl}/api/remote/voicevox/speaker", missing))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingResp.StatusCode);
        }

        using var unknown = new StringContent("{\"speakerId\":9}", Encoding.UTF8, "application/json");
        using (var unknownResp = await http.PostAsync($"{baseUrl}/api/remote/voicevox/speaker", unknown))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unknownResp.StatusCode);
        }

        using var change = new StringContent("{\"speakerId\":1}", Encoding.UTF8, "application/json");
        using var changeResp = await http.PostAsync($"{baseUrl}/api/remote/voicevox/speaker", change);
        Assert.Equal(HttpStatusCode.OK, changeResp.StatusCode);
        var changed = await changeResp.Content.ReadAsStringAsync();
        Assert.Contains("\"speakerId\":1", changed);
        Assert.Equal(1, handler.SpeakerId);
    }

    [Fact]
    public async Task Host_TogglesCharacterGrowWithoutOtherSettings()
    {
        var token = RemoteDoorPolicy.GenerateToken();
        var handler = new FakeRemoteHandler();
        await using var host = new RemoteHttpHost(IPAddress.Loopback, 0, token, handler);
        host.Start();

        var baseUrl = $"http://127.0.0.1:{host.BoundPort}";
        using var http = new HttpClient();

        using (var noAuth = await http.GetAsync($"{baseUrl}/api/remote/character-grow"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noAuth.StatusCode);
        }

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using (var getResp = await http.GetAsync($"{baseUrl}/api/remote/character-grow"))
        {
            Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
            var body = await getResp.Content.ReadAsStringAsync();
            Assert.Contains("\"enabled\":false", body);
        }

        using var missing = new StringContent("{}", Encoding.UTF8, "application/json");
        using (var missingResp = await http.PostAsync($"{baseUrl}/api/remote/character-grow", missing))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingResp.StatusCode);
        }

        using var turnOn = new StringContent("{\"enabled\":true}", Encoding.UTF8, "application/json");
        using var onResp = await http.PostAsync($"{baseUrl}/api/remote/character-grow", turnOn);
        Assert.Equal(HttpStatusCode.OK, onResp.StatusCode);
        var turnedOn = await onResp.Content.ReadAsStringAsync();
        Assert.Contains("\"enabled\":true", turnedOn);
        Assert.True(handler.CharacterGrowEnabled);

        using var turnOff = new StringContent("{\"enabled\":false}", Encoding.UTF8, "application/json");
        using var offResp = await http.PostAsync($"{baseUrl}/api/remote/character-grow", turnOff);
        Assert.Equal(HttpStatusCode.OK, offResp.StatusCode);
        Assert.False(handler.CharacterGrowEnabled);
        Assert.Equal(3, handler.SpeakerId);
    }

    [Fact]
    public async Task Host_LetsMiniApproveAGrowProposal()
    {
        var token = RemoteDoorPolicy.GenerateToken();
        var handler = new FakeRemoteHandler();
        await using var host = new RemoteHttpHost(IPAddress.Loopback, 0, token, handler);
        host.Start();

        var baseUrl = $"http://127.0.0.1:{host.BoundPort}";
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var turnOn = new StringContent("{\"enabled\":true}", Encoding.UTF8, "application/json");
        using (var onResp = await http.PostAsync($"{baseUrl}/api/remote/character-grow", turnOn))
        {
            Assert.Equal(HttpStatusCode.OK, onResp.StatusCode);
        }

        using (var noAuth = await new HttpClient().PostAsync(
            $"{baseUrl}/api/remote/character-grow/propose",
            new StringContent("{}", Encoding.UTF8, "application/json")))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noAuth.StatusCode);
        }

        using var propose = new StringContent("{}", Encoding.UTF8, "application/json");
        using var proposeResp = await http.PostAsync($"{baseUrl}/api/remote/character-grow/propose", propose);
        Assert.Equal(HttpStatusCode.OK, proposeResp.StatusCode);
        var proposed = await proposeResp.Content.ReadAsStringAsync();
        Assert.Contains("\"pending\":true", proposed);
        Assert.Contains("\"proposalId\":\"grow-1\"", proposed);
        Assert.Contains("アカリ", proposed);

        using var missing = new StringContent("{}", Encoding.UTF8, "application/json");
        using (var missingResp = await http.PostAsync($"{baseUrl}/api/remote/character-grow/proposal", missing))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingResp.StatusCode);
        }

        using var approve = new StringContent("{\"proposalId\":\"grow-1\",\"approve\":true}", Encoding.UTF8, "application/json");
        using var approveResp = await http.PostAsync($"{baseUrl}/api/remote/character-grow/proposal", approve);
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
        var approved = await approveResp.Content.ReadAsStringAsync();
        Assert.Contains("\"applied\":true", approved);
        Assert.True(handler.GrowApplied);
        Assert.Null(handler.PendingProposalId);

        using var again = await http.PostAsync($"{baseUrl}/api/remote/character-grow/proposal", approve);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }
}
