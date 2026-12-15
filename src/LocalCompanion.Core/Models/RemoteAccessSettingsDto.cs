using System.Text.Json.Serialization;

namespace LocalCompanion.Models;

/// <summary>スマートフォン連携（遠隔接続）のローカル設定。既定は常に無効・ループバック限定。</summary>
public sealed class RemoteAccessSettingsDto
{
    public const string DefaultBindAddress = "127.0.0.1";
    public const int DefaultPort = 8787;
    public const int MinPort = 1024;
    public const int MaxPort = 65535;

    public bool Enabled { get; set; }

    public string BindAddress { get; set; } = DefaultBindAddress;

    public int Port { get; set; } = DefaultPort;

    public string Token { get; set; } = "";

    public bool AllowMemoryAndRag { get; set; }

    public bool AllowVoicevox { get; set; } = true;

    public RemoteAccessSettingsDto Clone() => new()
    {
        Enabled = Enabled,
        BindAddress = BindAddress,
        Port = Port,
        Token = Token,
        AllowMemoryAndRag = AllowMemoryAndRag,
        AllowVoicevox = AllowVoicevox,
    };
}

/// <summary>待ち受け候補のネットワークアドレス。</summary>
public sealed record RemoteBindAddressOption(string Address, string Kind);

public sealed record RemoteHealthResponse(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("app")] string App,
    [property: JsonPropertyName("voicevoxAvailable")] bool VoicevoxAvailable,
    [property: JsonPropertyName("allowVoicevox")] bool AllowVoicevox,
    [property: JsonPropertyName("allowMemoryAndRag")] bool AllowMemoryAndRag,
    [property: JsonPropertyName("characterCount")] int CharacterCount,
    [property: JsonPropertyName("imageAttachEnabled")] bool ImageAttachEnabled = false);

public sealed record RemoteCharacterItem(
    [property: JsonPropertyName("presetFileName")] string PresetFileName,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("isDefault")] bool IsDefault)
{
    public const string DefaultPresetFileName = "__none__";

    /// <summary>既定 AI は空文字だとスマホ側が行ごと落とすので、同じ意味の印を別名でも出す。</summary>
    [JsonPropertyName("fileName")]
    public string FileName =>
        string.IsNullOrEmpty(PresetFileName) ? DefaultPresetFileName : PresetFileName;
}

public sealed record RemoteCharactersResponse(
    [property: JsonPropertyName("characters")] IReadOnlyList<RemoteCharacterItem> Characters);

public sealed record RemoteChatRequest(
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("presetFileName")] string? PresetFileName = null,
    [property: JsonPropertyName("useReasoning")] bool UseReasoning = false,
    [property: JsonPropertyName("imageBase64")] string? ImageBase64 = null);

public sealed record RemoteTtsRequest(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("speakerId")] int? SpeakerId = null);

public sealed record RemoteVoicevoxSpeakerItem(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("style")] string Style);

public sealed record RemoteVoicevoxSpeakersResponse(
    [property: JsonPropertyName("speakerId")] int SpeakerId,
    [property: JsonPropertyName("speakers")] IReadOnlyList<RemoteVoicevoxSpeakerItem> Speakers);

public sealed record RemoteVoicevoxSpeakerRequest(
    [property: JsonPropertyName("speakerId")] int? SpeakerId = null);

public sealed record RemoteCharacterGrowResponse(
    [property: JsonPropertyName("enabled")] bool Enabled);

public sealed record RemoteCharacterGrowRequest(
    [property: JsonPropertyName("enabled")] bool? Enabled = null);

public sealed record RemoteCharacterGrowProposalResponse(
    [property: JsonPropertyName("pending")] bool Pending,
    [property: JsonPropertyName("proposalId")] string? ProposalId = null,
    [property: JsonPropertyName("characterName")] string? CharacterName = null,
    [property: JsonPropertyName("reason")] string? Reason = null,
    [property: JsonPropertyName("diffPreview")] string? DiffPreview = null);

public sealed record RemoteCharacterGrowDecideRequest(
    [property: JsonPropertyName("proposalId")] string? ProposalId = null,
    [property: JsonPropertyName("approve")] bool? Approve = null);

public sealed record RemoteCharacterGrowDecideResponse(
    [property: JsonPropertyName("applied")] bool Applied);
