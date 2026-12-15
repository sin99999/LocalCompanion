using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LocalCompanion.Models;

namespace LocalCompanion.Services;

/// <summary>スマートフォン向け遠隔窓口の入力制限・境界判定・認証照合。</summary>
public static class RemoteDoorPolicy
{
    public const int MaxMessageChars = 4000;
    public const int MaxTtsChars = 1000;
    public const int MaxHeaderBytes = 16 * 1024;
    public const int MaxRequestBodyBytes = 64 * 1024;
    public const int MaxChatImageBytes = 1500 * 1024;
    public const int MaxChatRequestBodyBytes = 3 * 1024 * 1024;
    public const int MinTokenLength = 24;

    public const string SessionPrefix = "remote-door-";
    public const string SessionTitle = "Remote";

    public static string? Refusal(string? message, bool hasImage = false, bool allowPersonaUpdate = false)
    {
        if (string.IsNullOrWhiteSpace(message) && !hasImage)
            return "The message is empty.";

        var text = (message ?? "").Trim();
        if (text.Length > MaxMessageChars)
            return "The message is too long.";

        if (ChatExportRequestParser.TryParse(text, out _))
            return "This door does not write files.";

        if (!allowPersonaUpdate && CharacterSelfImproveIntent.LooksLikePersonaUpdateRequest(text))
            return "This door does not change character settings.";

        return null;
    }

    /// <summary>入っている話者の番号だけを返す。一覧に無い番号は拒む。</summary>
    public static VoicevoxSpeakerStyleDto? FindSpeaker(
        int speakerId,
        IReadOnlyList<VoicevoxSpeakerStyleDto> installed)
    {
        if (speakerId < 0)
            return null;

        foreach (var style in installed)
        {
            if (style.Id == speakerId)
                return style;
        }

        return null;
    }

    public static string? RefusalForTts(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "The text is empty.";

        var trimmed = text.Trim();
        if (trimmed.Length > MaxTtsChars)
            return "The text is too long.";

        return null;
    }

    /// <summary>登録済みプリセット名（または空文字＝既定 AI）のみを許可する。</summary>
    public static bool TryValidatePresetFileName(
        string? requestedFileName,
        IReadOnlyList<CharacterPresetInfo> registeredPresets,
        out string normalizedFileName)
    {
        normalizedFileName = CharacterPresetService.NoneSelection;
        if (string.IsNullOrWhiteSpace(requestedFileName)
            || string.Equals(requestedFileName.Trim(), RemoteCharacterItem.DefaultPresetFileName, StringComparison.Ordinal))
            return true;

        var trimmed = requestedFileName.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('/')
            || trimmed.Contains('\\')
            || Path.GetFileName(trimmed) != trimmed)
        {
            return false;
        }

        foreach (var preset in registeredPresets)
        {
            if (string.Equals(preset.FileName, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                normalizedFileName = preset.FileName;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 待ち受け許可アドレスは 127.0.0.1、プライベート LAN、Tailscale 等の CGNAT (100.64.0.0/10) のみ。
    /// 0.0.0.0 やパブリック IP への無制限な公開を拒否する。
    /// </summary>
    public static bool IsAllowedBindAddress(string? bindAddress, out IPAddress? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(bindAddress))
            return false;

        if (!IPAddress.TryParse(bindAddress.Trim(), out var ip))
            return false;

        if (ip.AddressFamily != AddressFamily.InterNetwork)
            return false;

        var b = ip.GetAddressBytes();
        // 127.0.0.1 のみ（ループバック）
        if (b[0] == 127 && b[1] == 0 && b[2] == 0 && b[3] == 1)
        {
            parsed = ip;
            return true;
        }

        // 100.64.0.0/10 (Tailscale / CGNAT)
        if (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
        {
            parsed = ip;
            return true;
        }

        // 192.168.0.0/16 (LAN)
        if (b[0] == 192 && b[1] == 168)
        {
            parsed = ip;
            return true;
        }

        // 10.0.0.0/8 (LAN)
        if (b[0] == 10)
        {
            parsed = ip;
            return true;
        }

        // 172.16.0.0/12 (LAN)
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
        {
            parsed = ip;
            return true;
        }

        return false;
    }

    public static bool IsValidPort(int port) =>
        port is >= RemoteAccessSettingsDto.MinPort and <= RemoteAccessSettingsDto.MaxPort;

    /// <summary>スマホから届く待ち受けか。127.0.0.1 はパソコン自身なので不可。</summary>
    public static bool IsPhoneReachableBind(string? bindAddress)
    {
        if (!IsAllowedBindAddress(bindAddress, out var ip) || ip is null)
            return false;

        var b = ip.GetAddressBytes();
        return !(b[0] == 127 && b[1] == 0 && b[2] == 0 && b[3] == 1);
    }

    public static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static bool VerifyBearerHeader(string? authorizationHeader, string expectedToken)
    {
        if (string.IsNullOrWhiteSpace(authorizationHeader)
            || string.IsNullOrWhiteSpace(expectedToken)
            || expectedToken.Length < MinTokenLength)
        {
            return false;
        }

        const string prefix = "Bearer ";
        if (!authorizationHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        var supplied = authorizationHeader[prefix.Length..].Trim();
        if (supplied.Length == 0)
            return false;

        var a = Encoding.UTF8.GetBytes(supplied);
        var b = Encoding.UTF8.GetBytes(expectedToken);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static string SessionIdFor(string presetKey)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(presetKey)))
            .ToLowerInvariant();
        return SessionPrefix + hash[..16];
    }

    public static bool IsDoorSession(string? sessionId) =>
        !string.IsNullOrEmpty(sessionId)
        && sessionId.StartsWith(SessionPrefix, StringComparison.Ordinal);

    public static string BuildEndpointUrl(string bindAddress, int port) =>
        $"http://{bindAddress.Trim()}:{port}";

    public static bool CanExposePairingQr(bool tokenRevealed, string? bindAddress, string? token) =>
        tokenRevealed
        && IsPhoneReachableBind(bindAddress)
        && !string.IsNullOrWhiteSpace(token)
        && token.Length >= MinTokenLength;

    public static bool CanCopyRemoteSecret(bool tokenRevealed, string? token) =>
        tokenRevealed
        && !string.IsNullOrWhiteSpace(token)
        && token.Length >= MinTokenLength;

    public static string FormatPairingPayload(string bindAddress, int port, string token)
    {
        var endpoint = BuildEndpointUrl(bindAddress, port);
        var payload = new
        {
            endpoint,
            url = endpoint,
            token = token ?? "",
        };
        return JsonSerializer.Serialize(payload);
    }

    public static string MaskToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return "";
        if (token.Length <= 8)
            return new string('*', token.Length);
        return token[..4] + new string('*', Math.Min(16, token.Length - 8)) + token[^4..];
    }
}

/// <summary>
/// 窓口の1往復を、完了と切断のどちらが先でも一度だけ履歴へ残すための印です。
/// </summary>
public sealed class DoorTurnSaveGate
{
    private readonly object _gate = new();
    private int _turn;
    private int _stored = -1;

    public void Begin()
    {
        lock (_gate)
            _turn++;
    }

    public bool TryClaim()
    {
        lock (_gate)
        {
            if (_turn == 0 || _stored == _turn)
                return false;
            _stored = _turn;
            return true;
        }
    }
}

public sealed class RemoteDoorException : Exception
{
    public int StatusCode { get; }

    public RemoteDoorException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }
}
