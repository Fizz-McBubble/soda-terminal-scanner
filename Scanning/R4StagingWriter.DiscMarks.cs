using System.Globalization;
using System.Text;
using System.Text.Json;
using Soda.DiscMarks;

namespace ZZZScannerNext.Scanning;

internal static partial class R4StagingWriter
{
    internal sealed record MarkTarget(int Index, string Desired);

    // Same canonical units as the web importer. Grid position is a navigation hint, never an identity.
    internal static string MarkIdentity(JsonElement disc)
    {
        if (disc.GetProperty("rarity").GetString() != "S") throw new InvalidDataException("mark_rank");
        var subs = disc.GetProperty("subStats").EnumerateArray().Select(line =>
        {
            var value = decimal.Round(line.GetProperty("value").GetDecimal() * 1000, 0, MidpointRounding.AwayFromZero);
            return string.Join(':', line.GetProperty("stat").GetString(), value.ToString("0", CultureInfo.InvariantCulture),
                line.GetProperty("upgrades").GetInt32().ToString(CultureInfo.InvariantCulture));
        }).Order(StringComparer.Ordinal);
        var key = string.Join('|', disc.GetProperty("setId").GetString(), disc.GetProperty("slot").GetRawText(),
            disc.GetProperty("level").GetRawText(), disc.GetProperty("mainStat").GetString(), string.Join(',', subs));
        return DiscMarkPlan.Digest(Encoding.UTF8.GetBytes(key));
    }

    internal static string? ReadyMarkIdentity(JsonElement item)
    {
        if (item.GetProperty("state").GetString() != "ready" || item.GetProperty("duplicate").GetBoolean() ||
            item.GetProperty("issues").GetArrayLength() != 0) return null;
        var disc = item.GetProperty("candidate");
        if (disc.GetProperty("rarity").GetString() != "S" || disc.GetProperty("subStats").EnumerateArray()
                .Any(s => s.GetProperty("confidence").GetString() == "low")) return null;
        return MarkIdentity(disc);
    }

    internal static MarkTarget[]? ResolveMarkTargets(DiscMarkPlan plan, int count, JsonElement anchor)
    {
        if (count != plan.WarehouseCount || anchor.GetProperty("sequence").GetInt32() != 1 ||
            ReadyMarkIdentity(anchor) != plan.Order[0]) return null;

        var targets = new List<MarkTarget>(plan.Total);
        for (var i = 0; i < plan.Order.Length; i++)
        {
            var key = plan.Order[i];
            var desired = plan.Lock.Contains(key) ? "locked" : plan.Discard.Contains(key) ? "discarded" : null;
            if (desired == null) continue;
            if (i == 0 && (!anchor.GetProperty("evidence").TryGetProperty("gameMark", out var mark)
                || mark.GetString() != "clear")) continue;
            targets.Add(new(i, desired));
        }
        return targets.ToArray();
    }

    internal static async Task<Func<R4ScanRecord, JsonElement>> CreateMarkReaderAsync()
    {
        var catalog = await LoadCatalogAsync();
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        return record => JsonSerializer.SerializeToElement(BuildItem(record, "marks", now, catalog));
    }

}
