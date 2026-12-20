using System.Text;

namespace LocalCompanion.Services.LlamaNative;

internal sealed record GgufModelMeta(
    string? Architecture,
    string? TokenizerModel,
    string? SizeLabel,
    int? BlockCount,
    int? NextNPredictLayers,
    string? GeneralType);

/// <summary>
/// GGUF v2/v3 の先頭メタデータだけを読む。外部通信や追加ライブラリは使わない。
/// </summary>
internal static class GgufHeaderReader
{
    private const uint GgufMagic = 0x46554747; // "GGUF"
    private const int MaxKvEntries = 4096;
    private const int MaxKeyBytes = 4096;
    private const int MaxValueStringBytes = 65536;
    private const ulong MaxArrayElements = 2_000_000;

    internal static GgufModelMeta? TryRead(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var buffered = new BufferedStream(fs, 65536);
            return TryRead(buffered, fs.Length);
        }
        catch
        {
            return null;
        }
    }

    internal static GgufModelMeta? TryRead(Stream stream, long totalLength)
    {
        try
        {
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            if (totalLength < 24 || reader.ReadUInt32() != GgufMagic)
                return null;

            var version = reader.ReadUInt32();
            if (version is not (2 or 3))
                return null;

            _ = reader.ReadUInt64(); // tensor_count
            var kvCount = reader.ReadUInt64();
            if (kvCount > MaxKvEntries)
                return null;

            string? arch = null;
            string? tokenizer = null;
            string? sizeLabel = null;
            string? generalType = null;
            int? blockCount = null;
            int? nextN = null;

            for (ulong i = 0; i < kvCount; i++)
            {
                var key = ReadString(reader, stream, totalLength, MaxKeyBytes);
                if (key is null)
                    return null;

                var valueType = reader.ReadUInt32();
                if (key.Equals("general.architecture", StringComparison.Ordinal) && valueType == 8)
                {
                    arch = ReadString(reader, stream, totalLength, MaxValueStringBytes);
                    continue;
                }
                if (key.Equals("general.type", StringComparison.Ordinal) && valueType == 8)
                {
                    generalType = ReadString(reader, stream, totalLength, MaxValueStringBytes);
                    continue;
                }
                if (key.Equals("general.size_label", StringComparison.Ordinal) && valueType == 8)
                {
                    sizeLabel = ReadString(reader, stream, totalLength, MaxValueStringBytes);
                    continue;
                }
                if (key.Equals("tokenizer.ggml.model", StringComparison.Ordinal) && valueType == 8)
                {
                    tokenizer = ReadString(reader, stream, totalLength, MaxValueStringBytes);
                    continue;
                }
                if (key.EndsWith(".block_count", StringComparison.Ordinal) && TryReadIntValue(reader, valueType, out var blocks))
                {
                    blockCount = blocks;
                    continue;
                }
                if (key.EndsWith(".nextn_predict_layers", StringComparison.Ordinal) && TryReadIntValue(reader, valueType, out var mtpLayers))
                {
                    nextN = mtpLayers;
                    continue;
                }

                if (!SkipValue(reader, stream, totalLength, valueType))
                    return null;
            }

            return new GgufModelMeta(arch, tokenizer, sizeLabel, blockCount, nextN, generalType);
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadString(BinaryReader reader, Stream stream, long totalLength, int maxBytes)
    {
        var len = reader.ReadUInt64();
        if (len > (ulong)maxBytes || len > (ulong)Math.Max(0, totalLength - stream.Position))
            return null;

        var bytes = reader.ReadBytes((int)len);
        return bytes.Length == (int)len ? Encoding.UTF8.GetString(bytes) : null;
    }

    private static bool TryReadIntValue(BinaryReader reader, uint valueType, out int value)
    {
        value = 0;
        switch (valueType)
        {
            case 0:
                value = reader.ReadByte();
                return true;
            case 1:
                value = reader.ReadSByte();
                return true;
            case 2:
                value = reader.ReadUInt16();
                return true;
            case 3:
                value = reader.ReadInt16();
                return true;
            case 4:
                var u32 = reader.ReadUInt32();
                if (u32 > int.MaxValue) return false;
                value = (int)u32;
                return true;
            case 5:
                value = reader.ReadInt32();
                return true;
            case 10:
                var u64 = reader.ReadUInt64();
                if (u64 > int.MaxValue) return false;
                value = (int)u64;
                return true;
            case 11:
                var i64 = reader.ReadInt64();
                if (i64 is < int.MinValue or > int.MaxValue) return false;
                value = (int)i64;
                return true;
            default:
                return false;
        }
    }

    private static bool SkipValue(BinaryReader reader, Stream stream, long totalLength, uint valueType)
    {
        var scalarSize = ScalarByteSize(valueType);
        if (scalarSize > 0)
            return SkipBytes(stream, totalLength, (ulong)scalarSize);

        if (valueType == 8)
            return SkipLengthPrefixedBytes(reader, stream, totalLength);

        if (valueType != 9)
            return false;

        var elemType = reader.ReadUInt32();
        var count = reader.ReadUInt64();
        if (count > MaxArrayElements)
            return false;

        var elemSize = ScalarByteSize(elemType);
        if (elemSize > 0)
            return SkipBytes(stream, totalLength, count * (ulong)elemSize);

        if (elemType == 8)
        {
            for (ulong i = 0; i < count; i++)
            {
                if (!SkipLengthPrefixedBytes(reader, stream, totalLength))
                    return false;
            }
            return true;
        }

        return false;
    }

    private static bool SkipLengthPrefixedBytes(BinaryReader reader, Stream stream, long totalLength)
    {
        var len = reader.ReadUInt64();
        return SkipBytes(stream, totalLength, len);
    }

    private static bool SkipBytes(Stream stream, long totalLength, ulong count)
    {
        var remaining = (ulong)Math.Max(0, totalLength - stream.Position);
        if (count > remaining)
            return false;

        if (stream.CanSeek)
        {
            stream.Seek((long)count, SeekOrigin.Current);
            return true;
        }

        var buffer = new byte[Math.Min(8192, (int)Math.Min(count, 8192))];
        var left = count;
        while (left > 0)
        {
            var read = stream.Read(buffer, 0, (int)Math.Min(left, (ulong)buffer.Length));
            if (read <= 0)
                return false;
            left -= (ulong)read;
        }
        return true;
    }

    private static int ScalarByteSize(uint valueType) => valueType switch
    {
        0 or 1 or 7 => 1,
        2 or 3 => 2,
        4 or 5 or 6 => 4,
        10 or 11 or 12 => 8,
        _ => 0,
    };
}
