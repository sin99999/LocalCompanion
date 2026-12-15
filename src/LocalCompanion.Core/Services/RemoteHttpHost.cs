using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using LocalCompanion.Models;

namespace LocalCompanion.Services;

/// <summary>遠隔 HTTP 窓口から呼び出される実処理インターフェース。</summary>
public interface IRemoteDoorHandler
{
    Task<RemoteHealthResponse> GetHealthAsync(CancellationToken ct);
    Task<RemoteCharactersResponse> GetCharactersAsync(CancellationToken ct);
    IAsyncEnumerable<ChatStreamChunkDto> StreamChatAsync(RemoteChatRequest request, CancellationToken ct);
    Task SaveInterruptedDoorReplyAsync(RemoteChatRequest request, string partialAssistant, CancellationToken ct);
    Task<byte[]> SynthesizeTtsAsync(RemoteTtsRequest request, CancellationToken ct);
    Task<RemoteVoicevoxSpeakersResponse> GetVoicevoxSpeakersAsync(CancellationToken ct);
    Task<RemoteVoicevoxSpeakersResponse> SetVoicevoxSpeakerAsync(RemoteVoicevoxSpeakerRequest request, CancellationToken ct);
    Task<RemoteCharacterGrowResponse> GetCharacterGrowAsync(CancellationToken ct);
    Task<RemoteCharacterGrowResponse> SetCharacterGrowAsync(RemoteCharacterGrowRequest request, CancellationToken ct);
    Task<RemoteCharacterGrowProposalResponse> ProposeCharacterGrowAsync(CancellationToken ct);
    Task<RemoteCharacterGrowDecideResponse> DecideCharacterGrowAsync(RemoteCharacterGrowDecideRequest request, CancellationToken ct);
}

/// <summary>
/// 管理者権限不要な TcpListener ベースの軽量 HTTP/1.1 + SSE 受付ホスト。
/// 全エンドポイントで Bearer トークン認証を必須とし、許可された口だけを扱う。
/// </summary>
public sealed class RemoteHttpHost : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IPAddress _bindIp;
    private readonly int _requestedPort;
    private volatile string _token;
    private readonly IRemoteDoorHandler _handler;
    // 認証前の読み取りと、認証後の処理は別の枠で数える。
    // 未認証の待ちが、認証済みの会話枠を埋めないようにする。
    private const int AuthenticatedSlotCount = 8;
    private const int HandshakeSlotCount = 32;
    private readonly SemaphoreSlim _connectionSlots = new(AuthenticatedSlotCount, AuthenticatedSlotCount);
    private readonly SemaphoreSlim _handshakeSlots = new(HandshakeSlotCount, HandshakeSlotCount);

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

    public RemoteHttpHost(IPAddress bindIp, int port, string token, IRemoteDoorHandler handler)
    {
        _bindIp = bindIp;
        _requestedPort = port;
        _token = token;
        _handler = handler;
    }

    public bool IsRunning => _listener is not null && _cts is { IsCancellationRequested: false };

    public int BoundPort => (_listener?.LocalEndpoint as IPEndPoint)?.Port ?? _requestedPort;

    public string BoundAddress => _bindIp.ToString();

    public void UpdateToken(string token)
    {
        _token = token;
    }

    public void StopListening()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            /* ignore */
        }

        try
        {
            _listener?.Stop();
        }
        catch
        {
            /* ignore */
        }
    }

    public void Start()
    {
        if (IsRunning)
            return;

        var listener = new TcpListener(_bindIp, _requestedPort);
        listener.Start(backlog: 16);
        _listener = listener;
        _cts = new CancellationTokenSource();
        _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested)
                    break;
                continue;
            }

            if (!_handshakeSlots.Wait(0))
            {
                try
                {
                    using (client)
                    using (var stream = client.GetStream())
                    {
                        await WriteJsonErrorAsync(stream, 503, "Too many concurrent requests.", CancellationToken.None);
                        GracefulHalfClose(client);
                    }
                }
                catch
                {
                    /* ignore */
                }
                continue;
            }

            _ = HandleClientAsync(client, ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken hostCt)
    {
        var releaseHandshake = true;
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                client.NoDelay = true;
                var request = await ReadHttpRequestAsync(stream, hostCt);
                if (request is null)
                    return;

                if (request.ErrorStatus != 0)
                {
                    await WriteJsonErrorAsync(stream, request.ErrorStatus, request.ErrorMessage ?? "Bad request.", hostCt);
                    GracefulHalfClose(client);
                    return;
                }

                // 全エンドポイントで認証を必須にする
                request.Headers.TryGetValue("authorization", out var authHeader);
                if (!RemoteDoorPolicy.VerifyBearerHeader(authHeader, _token))
                {
                    await WriteJsonErrorAsync(stream, 401, "Unauthorized.", hostCt);
                    GracefulHalfClose(client);
                    return;
                }

                if (!_connectionSlots.Wait(0))
                {
                    await WriteJsonErrorAsync(stream, 503, "Too many concurrent requests.", hostCt);
                    GracefulHalfClose(client);
                    return;
                }

                _handshakeSlots.Release();
                releaseHandshake = false;
                try
                {
                    await DispatchAsync(stream, request, hostCt);
                    GracefulHalfClose(client);
                }
                finally
                {
                    _connectionSlots.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
            /* shutdown or disconnect */
        }
        catch (IOException)
        {
            /* client disconnected */
        }
        catch (SocketException)
        {
            /* client disconnected */
        }
        catch
        {
            /* never crash host on malformed client */
        }
        finally
        {
            if (releaseHandshake)
                _handshakeSlots.Release();
        }
    }

    private async Task DispatchAsync(NetworkStream stream, ParsedHttpRequest req, CancellationToken ct)
    {
        var method = req.Method.ToUpperInvariant();
        var path = req.Path;

        try
        {
            if (method == "GET" && path == "/api/remote/health")
            {
                var health = await _handler.GetHealthAsync(ct);
                await WriteJsonAsync(stream, 200, health, ct);
                return;
            }

            if (method == "GET" && path == "/api/remote/characters")
            {
                var chars = await _handler.GetCharactersAsync(ct);
                await WriteJsonAsync(stream, 200, chars, ct);
                return;
            }

            if (method == "POST" && path == "/api/remote/chat/stream")
            {
                if (req.Body.Length > RemoteDoorPolicy.MaxRequestBodyBytes
                    && DeserializeBody<RemoteChatRequest>(req.Body) is not { ImageBase64: { Length: > 0 } })
                {
                    await WriteJsonErrorAsync(stream, 413, "Request body too large.", ct);
                    return;
                }

                var chatReq = DeserializeBody<RemoteChatRequest>(req.Body);
                if (chatReq is null)
                {
                    await WriteJsonErrorAsync(stream, 400, "Invalid JSON body.", ct);
                    return;
                }

                var imageRefusal = RemoteDoorImage.Refusal(chatReq.ImageBase64, out var imageDataUrl);
                if (imageRefusal is not null)
                {
                    await WriteJsonErrorAsync(stream, 400, imageRefusal, ct);
                    return;
                }

                if (imageDataUrl is not null)
                    chatReq = chatReq with { ImageBase64 = imageDataUrl };

                var grow = await _handler.GetCharacterGrowAsync(ct);
                var refusal = RemoteDoorPolicy.Refusal(
                    chatReq.Message,
                    imageDataUrl is not null,
                    allowPersonaUpdate: grow.Enabled);
                if (refusal is not null)
                {
                    await WriteJsonErrorAsync(stream, 400, refusal, ct);
                    return;
                }

                await StreamChatResponseAsync(stream, chatReq, ct);
                return;
            }

            if (method == "POST" && path == "/api/remote/tts")
            {
                var ttsReq = DeserializeBody<RemoteTtsRequest>(req.Body);
                if (ttsReq is null)
                {
                    await WriteJsonErrorAsync(stream, 400, "Invalid JSON body.", ct);
                    return;
                }

                var refusal = RemoteDoorPolicy.RefusalForTts(ttsReq.Text);
                if (refusal is not null)
                {
                    await WriteJsonErrorAsync(stream, 400, refusal, ct);
                    return;
                }

                var wav = await _handler.SynthesizeTtsAsync(ttsReq, ct);
                await WriteBinaryAsync(stream, 200, "audio/wav", wav, ct);
                return;
            }

            if (method == "GET" && path == "/api/remote/voicevox/speakers")
            {
                var speakers = await _handler.GetVoicevoxSpeakersAsync(ct);
                await WriteJsonAsync(stream, 200, speakers, ct);
                return;
            }

            if (method == "POST" && path == "/api/remote/voicevox/speaker")
            {
                var speakerReq = DeserializeBody<RemoteVoicevoxSpeakerRequest>(req.Body);
                if (speakerReq?.SpeakerId is null)
                {
                    await WriteJsonErrorAsync(stream, 400, "speakerId is required.", ct);
                    return;
                }

                var speakers = await _handler.SetVoicevoxSpeakerAsync(speakerReq, ct);
                await WriteJsonAsync(stream, 200, speakers, ct);
                return;
            }

            if (method == "GET" && path == "/api/remote/character-grow")
            {
                var grow = await _handler.GetCharacterGrowAsync(ct);
                await WriteJsonAsync(stream, 200, grow, ct);
                return;
            }

            if (method == "POST" && path == "/api/remote/character-grow")
            {
                var growReq = DeserializeBody<RemoteCharacterGrowRequest>(req.Body);
                if (growReq?.Enabled is null)
                {
                    await WriteJsonErrorAsync(stream, 400, "enabled is required.", ct);
                    return;
                }

                var grow = await _handler.SetCharacterGrowAsync(growReq, ct);
                await WriteJsonAsync(stream, 200, grow, ct);
                return;
            }

            if (method == "POST" && path == "/api/remote/character-grow/propose")
            {
                var proposal = await _handler.ProposeCharacterGrowAsync(ct);
                await WriteJsonAsync(stream, 200, proposal, ct);
                return;
            }

            if (method == "POST" && path == "/api/remote/character-grow/proposal")
            {
                var decideReq = DeserializeBody<RemoteCharacterGrowDecideRequest>(req.Body);
                if (decideReq?.ProposalId is null || decideReq.Approve is null)
                {
                    await WriteJsonErrorAsync(stream, 400, "proposalId and approve are required.", ct);
                    return;
                }

                var decided = await _handler.DecideCharacterGrowAsync(decideReq, ct);
                await WriteJsonAsync(stream, 200, decided, ct);
                return;
            }

            await WriteJsonErrorAsync(stream, 404, "Not found.", ct);
        }
        catch (RemoteDoorException ex)
        {
            await WriteJsonErrorAsync(stream, ex.StatusCode, ex.Message, ct);
        }
        catch (OperationCanceledException)
        {
            /* client cancelled */
        }
        catch (InvalidOperationException)
        {
            await WriteJsonErrorAsync(stream, 503, "The local engine is not ready.", ct);
        }
        catch
        {
            await WriteJsonErrorAsync(stream, 500, "Internal error.", ct);
        }
    }

    private async Task StreamChatResponseAsync(
        NetworkStream stream,
        RemoteChatRequest chatReq,
        CancellationToken hostCt)
    {
        var headersSent = false;
        var completed = false;
        var sent = new StringBuilder();
        using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(hostCt);
        using var watchCts = new CancellationTokenSource();
        var watch = WatchClientDisconnect(stream, reqCts, watchCts.Token);
        try
        {
            await using var enumerator = _handler.StreamChatAsync(chatReq, reqCts.Token).GetAsyncEnumerator(reqCts.Token);
            while (true)
            {
                bool moved;
                try
                {
                    moved = await enumerator.MoveNextAsync();
                }
                catch (RemoteDoorException ex)
                {
                    if (!headersSent)
                    {
                        await WriteJsonErrorAsync(stream, ex.StatusCode, ex.Message, hostCt);
                    }
                    else
                    {
                        await WriteSseEventAsync(stream, new { type = "error", message = ex.Message }, hostCt);
                    }
                    return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (InvalidOperationException)
                {
                    if (!headersSent)
                        await WriteJsonErrorAsync(stream, 503, "The local model is not ready.", hostCt);
                    else
                        await WriteSseEventAsync(stream, new { type = "error", message = "The local model is not ready." }, hostCt);
                    return;
                }

                if (!moved)
                    break;

                if (!headersSent)
                {
                    var head =
                        "HTTP/1.1 200 OK\r\n" +
                        "Content-Type: text/event-stream; charset=utf-8\r\n" +
                        "Cache-Control: no-store\r\n" +
                        "X-Content-Type-Options: nosniff\r\n" +
                        "Connection: close\r\n\r\n";
                    var headBytes = Encoding.ASCII.GetBytes(head);
                    await stream.WriteAsync(headBytes, reqCts.Token);
                    await stream.FlushAsync(reqCts.Token);
                    headersSent = true;
                }

                var chunk = enumerator.Current;
                if (chunk.Done)
                    completed = true;
                await WriteSseEventAsync(
                    stream,
                    new
                    {
                        type = chunk.Type,
                        text = chunk.Text,
                        characterName = chunk.CharacterName,
                        done = chunk.Done,
                        reasoningText = chunk.ReasoningText,
                    },
                    reqCts.Token);
                if (!completed
                    && string.Equals(chunk.Type, "content", StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(chunk.Text))
                {
                    sent.Append(chunk.Text);
                }
            }

            if (!headersSent)
            {
                await WriteJsonErrorAsync(stream, 500, "Empty response.", hostCt);
            }
        }
        finally
        {
            watchCts.Cancel();
            if (!completed)
            {
                try
                {
                    reqCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    /* already closed */
                }

                var partial = sent.ToString().Trim();
                if (partial.Length > 0)
                {
                    try
                    {
                        await _handler.SaveInterruptedDoorReplyAsync(chatReq, partial, CancellationToken.None);
                    }
                    catch
                    {
                        /* 切れたあとの保存失敗で窓口を落とさない */
                    }
                }
            }

            try
            {
                await watch.WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch
            {
                /* 監視の終了は待たない */
            }
        }
    }

    private static async Task WatchClientDisconnect(NetworkStream stream, CancellationTokenSource reqCts, CancellationToken watchCt)
    {
        var one = new byte[1];
        try
        {
            var read = await stream.ReadAsync(one, watchCt);
            if (watchCt.IsCancellationRequested)
                return;
            if (read == 0)
            {
                try
                {
                    reqCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    /* request already finished */
                }
            }
        }
        catch (OperationCanceledException)
        {
            /* 応答が終わったので監視を閉じた */
        }
        catch (IOException)
        {
            try
            {
                reqCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                /* request already finished */
            }
        }
        catch (ObjectDisposedException)
        {
            /* socket already closed */
        }
    }

    private static async Task WriteSseEventAsync(NetworkStream stream, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload, JsonOpts);
        var line = $"data: {json}\n\n";
        var bytes = Encoding.UTF8.GetBytes(line);
        await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }

    private static T? DeserializeBody<T>(byte[] body)
    {
        if (body.Length == 0)
            return default;
        try
        {
            return JsonSerializer.Deserialize<T>(body, JsonOpts);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static async Task<ParsedHttpRequest?> ReadHttpRequestAsync(NetworkStream stream, CancellationToken hostCt)
    {
        using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(hostCt);
        readTimeout.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = readTimeout.Token;

        var buffer = new byte[4096];
        using var ms = new MemoryStream();
        var headerEnd = -1;

        while (headerEnd < 0)
        {
            var n = await stream.ReadAsync(buffer, ct);
            if (n == 0)
                return null;

            ms.Write(buffer, 0, n);
            if (ms.Length > RemoteDoorPolicy.MaxHeaderBytes)
                return ParsedHttpRequest.Error(431, "Request headers too large.");

            headerEnd = FindHeaderEnd(ms.GetBuffer(), (int)ms.Length);
        }

        var rawBuf = ms.GetBuffer();
        var totalLen = (int)ms.Length;
        var headerText = Encoding.ASCII.GetString(rawBuf, 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0)
            return ParsedHttpRequest.Error(400, "Malformed request.");

        var parts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return ParsedHttpRequest.Error(400, "Malformed request line.");

        var method = parts[0];
        var rawTarget = parts[1];
        var qIdx = rawTarget.IndexOf('?');
        var path = qIdx >= 0 ? rawTarget[..qIdx] : rawTarget;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon <= 0)
                continue;
            var key = lines[i][..colon].Trim();
            var val = lines[i][(colon + 1)..].Trim();
            headers[key] = val;
        }

        var contentLength = 0;
        if (headers.TryGetValue("content-length", out var clRaw))
        {
            if (!int.TryParse(clRaw, out contentLength) || contentLength < 0)
                return ParsedHttpRequest.Error(400, "Invalid Content-Length.");
            var maxBody = string.Equals(path, "/api/remote/chat/stream", StringComparison.Ordinal)
                ? RemoteDoorPolicy.MaxChatRequestBodyBytes
                : RemoteDoorPolicy.MaxRequestBodyBytes;
            if (contentLength > maxBody)
                return ParsedHttpRequest.Error(413, "Request body too large.");
        }

        var bodyStart = headerEnd + 4;
        var body = new byte[contentLength];
        var already = Math.Min(contentLength, Math.Max(0, totalLen - bodyStart));
        if (already > 0)
            Buffer.BlockCopy(rawBuf, bodyStart, body, 0, already);

        var offset = already;
        while (offset < contentLength)
        {
            var n = await stream.ReadAsync(body.AsMemory(offset, contentLength - offset), ct);
            if (n == 0)
                return ParsedHttpRequest.Error(400, "Incomplete request body.");
            offset += n;
        }

        return new ParsedHttpRequest(method, path, headers, body, 0, null);
    }

    private static int FindHeaderEnd(byte[] buf, int len)
    {
        for (var i = 0; i <= len - 4; i++)
        {
            if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static void GracefulHalfClose(TcpClient client)
    {
        try
        {
            client.Client.Shutdown(SocketShutdown.Send);
            var drain = new byte[4096];
            client.ReceiveTimeout = 200;
            var total = 0;
            while (total < 128 * 1024)
            {
                var n = client.Client.Receive(drain);
                if (n <= 0)
                    break;
                total += n;
            }
        }
        catch
        {
            /* ignore */
        }
    }

    private static Task WriteJsonErrorAsync(NetworkStream stream, int statusCode, string message, CancellationToken ct) =>
        WriteJsonAsync(stream, statusCode, new { error = message }, ct);

    private static Task WriteJsonAsync(NetworkStream stream, int statusCode, object payload, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
        return WriteBinaryAsync(stream, statusCode, "application/json; charset=utf-8", bytes, ct);
    }

    private static async Task WriteBinaryAsync(
        NetworkStream stream,
        int statusCode,
        string contentType,
        byte[] body,
        CancellationToken ct)
    {
        var reason = statusCode switch
        {
            200 => "OK",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            408 => "Request Timeout",
            409 => "Conflict",
            413 => "Payload Too Large",
            431 => "Request Header Fields Too Large",
            503 => "Service Unavailable",
            _ => "Internal Server Error",
        };

        var header =
            $"HTTP/1.1 {statusCode} {reason}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Cache-Control: no-store\r\n" +
            "X-Content-Type-Options: nosniff\r\n" +
            "Connection: close\r\n\r\n";

        var headerBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(headerBytes, ct);
        if (body.Length > 0)
            await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            /* ignore */
        }

        try
        {
            _listener?.Stop();
        }
        catch
        {
            /* ignore */
        }

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch
            {
                /* ignore */
            }
        }

        _listener = null;
        _cts?.Dispose();
        _cts = null;
        _connectionSlots.Dispose();
    }

    private sealed record ParsedHttpRequest(
        string Method,
        string Path,
        Dictionary<string, string> Headers,
        byte[] Body,
        int ErrorStatus,
        string? ErrorMessage)
    {
        public static ParsedHttpRequest Error(int status, string message) =>
            new("", "", new(StringComparer.OrdinalIgnoreCase), Array.Empty<byte>(), status, message);
    }
}
