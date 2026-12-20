using System.Text;
using LocalCompanion.Services.LlamaNative;

namespace LocalCompanion.Core.Tests;

/// <summary>
/// GGUF ヘッダーの読み取り（アーキテクチャ、トークナイザ、層数、MTP 予測層数）と
/// 破損ファイルで例外を投げないことを確認する。
/// </summary>
public sealed class GgufHeaderReaderTests
{
    [Fact]
    public void TryRead_ParsesArchTokenizerBlocksAndMtp()
    {
        var bytes = BuildSyntheticGguf(
            ("general.architecture", "qwen35"),
            ("general.type", "model"),
            ("general.size_label", "9B"),
            ("tokenizer.ggml.model", "gpt2"),
            ("qwen35.block_count", 33u),
            ("qwen35.nextn_predict_layers", 1u));

        using var ms = new MemoryStream(bytes);
        var meta = GgufHeaderReader.TryRead(ms, bytes.Length);

        Assert.NotNull(meta);
        Assert.Equal("qwen35", meta.Architecture);
        Assert.Equal("model", meta.GeneralType);
        Assert.Equal("9B", meta.SizeLabel);
        Assert.Equal("gpt2", meta.TokenizerModel);
        Assert.Equal(33, meta.BlockCount);
        Assert.Equal(1, meta.NextNPredictLayers);
    }

    [Fact]
    public void TryRead_SkipsStringArrayBeforeTargetKey()
    {
        var bytes = BuildSyntheticGguf(
            ("tokenizer.ggml.tokens", new[] { "hello", "world", "!" }),
            ("general.architecture", "gemma4"),
            ("gemma4.block_count", 42u));

        using var ms = new MemoryStream(bytes);
        var meta = GgufHeaderReader.TryRead(ms, bytes.Length);

        Assert.NotNull(meta);
        Assert.Equal("gemma4", meta.Architecture);
        Assert.Equal(42, meta.BlockCount);
        Assert.Null(meta.NextNPredictLayers);
    }

    [Fact]
    public void TryRead_NonGguf_ReturnsNull()
    {
        var bytes = Encoding.ASCII.GetBytes("not a gguf file at all");
        using var ms = new MemoryStream(bytes);
        Assert.Null(GgufHeaderReader.TryRead(ms, bytes.Length));
    }

    private static byte[] BuildSyntheticGguf(params (string Key, object Value)[] entries)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        w.Write(Encoding.ASCII.GetBytes("GGUF"));
        w.Write(3u);
        w.Write(0UL);
        w.Write((ulong)entries.Length);

        foreach (var (key, value) in entries)
        {
            WriteString(w, key);
            switch (value)
            {
                case string s:
                    w.Write(8u);
                    WriteString(w, s);
                    break;
                case uint u:
                    w.Write(4u);
                    w.Write(u);
                    break;
                case string[] arr:
                    w.Write(9u);
                    w.Write(8u);
                    w.Write((ulong)arr.Length);
                    foreach (var item in arr)
                        WriteString(w, item);
                    break;
            }
        }

        w.Flush();
        return ms.ToArray();
    }

    private static void WriteString(BinaryWriter w, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        w.Write((ulong)bytes.Length);
        w.Write(bytes);
    }
}
