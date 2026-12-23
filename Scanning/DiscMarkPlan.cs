using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

#if SODA_MARK_HELPER
namespace ZZZScannerHelper;
#else
namespace Soda.DiscMarks;
#endif

// No coordinates, paths, hotkeys or unmark operation are accepted from a web page.
internal sealed record DiscMarkPlan(string Id, string Inventory, HashSet<string> Lock, HashSet<string> Discard,
    string[] Order, int WarehouseCount)
{
    // End-to-end: a membership-only v3 fork must reject this request even if a new helper
    // is paired with an older runtime after repair or rollback.
    internal const int Version = 4;
    internal const int Limit = 410_000;
    internal int Total => Lock.Count + Discard.Count;
    internal static string Digest(byte[] body) => Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();

    internal static DiscMarkPlan Parse(byte[] body)
    {
        if (body.Length is < 1 or > Limit) throw new InvalidDataException();
        var root = JsonNode.Parse(body, documentOptions: new JsonDocumentOptions { MaxDepth = 4 })!.AsObject();
        if (root.Count != 8 || root["schema"]?.GetValue<string>() != $"soda-disc-marks/{Version}" ||
            root["confirmed"]?.GetValue<bool>() != true ||
            !Guid.TryParseExact(root["id"]?.GetValue<string>(), "D", out var id)) throw new InvalidDataException();
        static string Hash(JsonNode? value)
        {
            if (value?.GetValue<string>() is not { Length: 64 } s || !s.All(char.IsAsciiHexDigitLower))
                throw new InvalidDataException();
            return s;
        }
        HashSet<string> Read(string field)
        {
            var list = root[field]!.AsArray();
            var hashes = list.Select(Hash).ToHashSet(StringComparer.Ordinal);
            if (list.Count != hashes.Count) throw new InvalidDataException();
            return hashes;
        }
        var order = root["order"]!.AsArray().Select(Hash).ToArray();
        var plan = new DiscMarkPlan(id.ToString("D"), Hash(root["inventory"]), Read("lock"), Read("discard"),
            order, root["total"]!.GetValue<int>());
        if (plan.WarehouseCount is < 1 or > 3000 || order.Length < 1 || order.Length > plan.WarehouseCount ||
            plan.Total is < 1 or > 3000 || plan.Lock.Overlaps(plan.Discard) ||
            Digest(Encoding.UTF8.GetBytes(string.Join('\n', order.Order(StringComparer.Ordinal)))) != plan.Inventory)
            throw new InvalidDataException();
        // Identical panels occupy real slots, but can never be chosen as targets.
        var unique = order.GroupBy(k => k).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
        if (!plan.Lock.IsSubsetOf(unique) || !plan.Discard.IsSubsetOf(unique)) throw new InvalidDataException();
        return plan;
    }

    internal static DiscMarkPlan Load(string root, string expected)
    {
        var file = new FileInfo(Path.Combine(root, "disc-mark-request.json"));
        if (file.Length is < 1 or > Limit) throw new InvalidDataException();
        var body = File.ReadAllBytes(file.FullName);
        if (Digest(body) != expected) throw new InvalidDataException();
        return Parse(body);
    }

    internal JsonObject Receipt(string phase, int locked = 0, int discarded = 0, int visited = 0) =>
        new() { ["id"] = Id, ["phase"] = phase, ["locked"] = locked, ["discarded"] = discarded,
            ["visited"] = visited, ["total"] = Total };
}
