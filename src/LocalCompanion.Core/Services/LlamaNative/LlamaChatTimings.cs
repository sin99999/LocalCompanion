using System.Globalization;
using System.Text.Json;

namespace LocalCompanion.Services.LlamaNative;

/// <summary>llama-server の SSE / JSON から生成 tok/s を拾う。</summary>
internal static class LlamaChatTimings
{
    internal static int? TryReadContextTokens(JsonElement root)
    {
        if (!TryGetTimings(root, out var timings))
            return null;
        if (!TryNonNegativeCount(timings, "cache_n", out var cache)
            || !TryNonNegativeCount(timings, "prompt_n", out var prompt)
            || !TryNonNegativeCount(timings, "predicted_n", out var predicted))
            return null;

        var sum = (long)cache + prompt + predicted;
        if (sum <= 0 || sum > int.MaxValue)
            return null;
        return (int)sum;
    }

    internal static double? TryReadPredictedPerSecond(JsonElement root)
    {
        if (!TryGetTimings(root, out var timings))
            return null;

        if (timings.TryGetProperty("predicted_per_second", out var pps)
            && TryPositiveDouble(pps, out var direct))
            return direct;

        if (timings.TryGetProperty("predicted_n", out var nEl)
            && timings.TryGetProperty("predicted_ms", out var msEl)
            && TryPositiveDouble(nEl, out var n)
            && TryPositiveDouble(msEl, out var ms))
            return n / (ms / 1000.0);

        return null;
    }

    internal static string FormatTokPerSec(double value) =>
        value.ToString("0.0", CultureInfo.InvariantCulture);

    private static bool TryGetTimings(JsonElement root, out JsonElement timings)
    {
        timings = default;
        if (root.ValueKind != JsonValueKind.Object)
            return false;
        if (root.TryGetProperty("timings", out var nested))
        {
            timings = nested;
            return nested.ValueKind == JsonValueKind.Object;
        }

        if (root.TryGetProperty("predicted_per_second", out _))
        {
            timings = root;
            return true;
        }

        return false;
    }

    private static bool TryNonNegativeCount(JsonElement timings, string name, out int value)
    {
        value = 0;
        if (!timings.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Number)
            return false;
        if (el.TryGetInt32(out var n) && n >= 0)
        {
            value = n;
            return true;
        }

        if (!el.TryGetDouble(out var raw) || raw < 0 || raw > int.MaxValue || double.IsNaN(raw) || double.IsInfinity(raw))
            return false;
        var rounded = Math.Round(raw);
        if (Math.Abs(raw - rounded) > 0.001)
            return false;
        value = (int)rounded;
        return true;
    }

    private static bool TryPositiveDouble(JsonElement el, out double value)
    {
        value = 0;
        if (!el.TryGetDouble(out var raw) || raw <= 0 || double.IsNaN(raw) || double.IsInfinity(raw))
            return false;
        value = raw;
        return true;
    }
}
