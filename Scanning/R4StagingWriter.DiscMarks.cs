using System.Globalization;
using System.Text;
using System.Text.Json;
using Soda.DiscMarks;

namespace ZZZScannerNext.Scanning;

internal static partial class R4StagingWriter
{
    internal sealed record MarkTarget(int Index, string Desired);

    // Same canonical units as the web importer. Only the first panel is read here.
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

    internal static MarkTarget[]? ResolveMarkTargets(DiscMarkPlan plan, int count, JsonElement anchor)
    {
        if (count != plan.WarehouseCount || anchor.GetProperty("sequence").GetInt32() != 1 ||
            anchor.GetProperty("state").GetString() != "ready" || anchor.GetProperty("duplicate").GetBoolean() ||
            anchor.GetProperty("issues").GetArrayLength() != 0 ||
            anchor.GetProperty("candidate").GetProperty("subStats").EnumerateArray()
                .Any(s => s.GetProperty("confidence").GetString() == "low") ||
            MarkIdentity(anchor.GetProperty("candidate")) != plan.Order[0]) return null;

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

    internal static async Task<MarkTarget[]?> MatchGameMarksAsync(DiscMarkPlan plan, int count, R4ScanRecord anchor)
    {
        var catalog = await LoadCatalogAsync();
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        return ResolveMarkTargets(plan, count, JsonSerializer.SerializeToElement(BuildItem(anchor, "marks", now, catalog)));
    }

}
