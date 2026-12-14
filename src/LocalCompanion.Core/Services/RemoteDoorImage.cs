namespace LocalCompanion.Services;

/// <summary>遠隔窓口が受け取る画像の大きさ、形式、base64 を確かめる。</summary>
public static class RemoteDoorImage
{
    public static string? Refusal(string? imageBase64, out string? dataUrl)
    {
        dataUrl = null;
        if (string.IsNullOrWhiteSpace(imageBase64))
            return null;

        var raw = imageBase64.Trim();
        if (raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var comma = raw.IndexOf(',');
            if (comma < 0 || comma == raw.Length - 1)
                return "The image is not valid base64.";
            raw = raw[(comma + 1)..];
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(raw);
        }
        catch (FormatException)
        {
            return "The image is not valid base64.";
        }

        if (bytes.Length == 0)
            return "The image is empty.";
        if (bytes.Length > RemoteDoorPolicy.MaxChatImageBytes)
            return "The image is too large.";
        if (!IsJpeg(bytes) && !IsPng(bytes) && !ChatAttachmentFileRules.IsWebp(bytes))
            return "The image type is not supported.";

        dataUrl = ChatAttachmentFileRules.ToDataUrl(bytes);
        return null;
    }

    private static bool IsJpeg(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static bool IsPng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
}
