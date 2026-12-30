using System.Text.Json;

namespace Soda.Scanner.Core;

public sealed record HistoricalRuntimePackage(
    string Version,
    string AssetName,
    long AssetSize,
    string AssetSha256,
    IReadOnlyList<RuntimeFile> Files);

public sealed record UninstallerStubIdentity(string Version, long Size, string Sha256);

public static class LegacyRuntimeCatalog
{
    // Published 1.0.8 catalog from e3590a3b; never trust a disk descriptor for deletion.
    public const string Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-8";
    public static IReadOnlyList<RuntimeFile> Files { get; } = Load("runtime-files-1.0.8.json");
    public static IReadOnlyList<RuntimeFile> Published100Files { get; } = Load("runtime-files-1.0.0.json");
    public static IReadOnlyList<RuntimeFile> Published102Files { get; } = Load("runtime-files-1.0.2.json");
    public static IReadOnlyList<RuntimeFile> Published105Files { get; } = Load("runtime-files-1.0.5.json");
    public static IReadOnlyList<RuntimeFile> Published106Files { get; } = Load("runtime-files-1.0.6.json");
    public static IReadOnlyList<RuntimeFile> Published107Files { get; } = Load("runtime-files-1.0.7.json");
    public static IReadOnlyList<RuntimeFile> Published109Files { get; } = Load("runtime-files-1.0.9.json");
    public static IReadOnlyList<RuntimeFile> Published110Files { get; } = Load("runtime-files-1.1.0.json");
    public static IReadOnlyList<RuntimeFile> Published111Files { get; } = Load("runtime-files-1.1.1.json");
    public static IReadOnlyList<RuntimeFile> Published112Files { get; } = Load("runtime-files-1.1.2.json");
    public static IReadOnlyList<RuntimeFile> Published113Files { get; } = Load("runtime-files-1.1.3.json");
    // 1.1.4 through 1.1.6 share the exact published RC8.14 runtime.
    public const string Published116Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-14-local-20261011";
    public static IReadOnlyList<RuntimeFile> Published116Files { get; } = Load("runtime-files-1.1.6.json");
    public const string Published117Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-15-local-20261015";
    public static IReadOnlyList<RuntimeFile> Published117Files { get; } = Load("runtime-files-1.1.7.json");
    public const string Published120Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-16-local-20261016";
    public static IReadOnlyList<RuntimeFile> Published120Files { get; } = Load("runtime-files-1.2.0.json");

    public static IReadOnlyList<RuntimeFile> Published121Files { get; } = Load("runtime-files-1.2.1.json");

    public static IReadOnlyList<RuntimeFile> Published122Files { get; } = Load("runtime-files-1.2.2.json");

    public const string Published123Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-19-local-20261021";
    public static IReadOnlyList<RuntimeFile> Published123Files { get; } = Load("runtime-files-1.2.3.json");

    // Delivered locally as product 1.2.4; preserve exact bytes for upgrade/recovery.
    public const string Published124Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-20-local-20261023";
    public static IReadOnlyList<RuntimeFile> Published124Files { get; } = Load("runtime-files-1.2.4.json");

    public const string Published125Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-21-local-20261023";
    public static IReadOnlyList<RuntimeFile> Published125Files { get; } = Load("runtime-files-1.2.5.json");

    public const string Published126Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-22-local-20261023";
    public static IReadOnlyList<RuntimeFile> Published126Files { get; } = Load("runtime-files-1.2.6.json");

    // Delivered and installed during local acceptance; keep its exact recovery identity.
    public const string Delivered127Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-23-local-20261026";
    public static IReadOnlyList<RuntimeFile> Delivered127Files { get; } = Load("runtime-files-1.2.7.json");

    public const string Delivered128Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-24-local-20261026";
    public static IReadOnlyList<RuntimeFile> Delivered128Files { get; } = Load("runtime-files-1.2.8.json");

    // Installed for acceptance; keep RC8.25 as an exact upgrade and recovery identity.
    public const string Delivered129Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-25-local-20261027";
    public static IReadOnlyList<RuntimeFile> Delivered129Files { get; } = Load("runtime-files-1.2.9.json");

    public const string Published131Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-26-local-20261027";
    public static IReadOnlyList<RuntimeFile> Published131Files { get; } = Load("runtime-files-1.3.1.json");

    public const string Published132Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-27-local-20261128";
    public static IReadOnlyList<RuntimeFile> Published132Files { get; } = Load("runtime-files-1.3.2.json");

    public const string Published139Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-32-local-20261215";
    public const string Candidate140Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-35-local-20261219";
    public const string Published141Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-36-local-20261219";
    public const string Candidate142Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-37-local-20261220";
    public const string Published144Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-41-local-20261221";
    public const string Published150Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-47-local-20261226";
    public const string Published151Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-48-local-20261228";
    public const string Candidate152Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-50-local-20261230";
    public const string Candidate149Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-46-local-20261226";
    public const string Published148Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-45-local-20261223";
    public const string Published147Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-44-local-20261222";
    public const string Published146Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-43-local-20261221";
    public const string Published145Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-42-local-20261221";
    public const string Published143Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-40-local-20261220";
    public const string Published133Version = "soda-scanner-zzz-next-ppocrv6-18-rc8-28-local-20261202";
    public static IReadOnlyList<RuntimeFile> Published133Files { get; } = Load("runtime-files-1.3.3.json");

    public static IReadOnlyList<HistoricalRuntimePackage> Packages { get; } = new List<HistoricalRuntimePackage>
    {
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-3", "soda-scanner-runtime-18-rc8-3-win-x64.zip", 142107129L, "722370a83ba93a9618d56c471e87c49d5a7ee8d75bd54e50e82f3f4f19efacc2", Published100Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-4", "soda-scanner-runtime-18-rc8-4-win-x64.zip", 128548618L, "de2735bb619a5a679a0b16e11637ade350fc2d4ab846aa48e81a61f474ce801b", Published102Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-5", "soda-scanner-runtime-18-rc8-5-win-x64.zip", 133910367L, "eb31c9084ef15d19906aed0929b5772389f1d40190ef1a9adf6b3216b46294d7", Published105Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-6", "soda-scanner-runtime-18-rc8-6-win-x64.zip", 133941203L, "47b9472664e01ce47ae9590bedd2ccced54165ed73af6941219320696d9f6b71", Published106Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-7", "soda-scanner-runtime-18-rc8-7-win-x64.zip", 133944562L, "474855cd91163828c02a992d263c7d9d9ac6169d857dfcc8b8c2250e6c949235", Published107Files),
        new(Version, "soda-scanner-runtime-18-rc8-8-win-x64.zip", 133950733L, "b6a7a178dff47ac14e8721f5c7343983a39b57222a47bd8846b94711a988d1b8", Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-9-local-20261011", "soda-scanner-runtime-18-rc8-9-local-20261011-win-x64.zip", 131734513L, "23402875cd433adf95ea98296a5deb36c3af652e0452dd3025e2bdc3027a3642", Published109Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-10-local-20261011", "soda-scanner-runtime-18-rc8-10-local-20261011-win-x64.zip", 131735730L, "8da6370490286a778f49977c4a3162a3b2059fb10056afb687e6627eec48519d", Published110Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-11-local-20261011", "soda-scanner-runtime-18-rc8-11-local-20261011-win-x64.zip", 131737531L, "677505a03dfe2f696e897b241243c690285cb642a7e731b834b6f74428cb2352", Published111Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-12-local-20261011", "soda-scanner-runtime-18-rc8-12-local-20261011-win-x64.zip", 131758206L, "82f4c7c4e162c0330d6e37614696d53a55b5c0efbca3847e1b1649dd4c336292", Published112Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-13-local-20261011", "soda-scanner-runtime-18-rc8-13-local-20261011-win-x64.zip", 131758361L, "fc3eeb8ca7c8f8ef033038f1673c98ad8e1973c348b800b6f1ef3fae551d8842", Published113Files),
        new(Published116Version, "soda-scanner-runtime-18-rc8-14-local-20261011-win-x64.zip", 131761101L, "91c72d605303af04cad3ae07d13d6b31c6a85e46dd2b7989464e50325d7ee31c", Published116Files),
        new(Published117Version, "soda-scanner-runtime-18-rc8-15-local-20261015-win-x64.zip", 131762244L, "5cb44df256e3d36470f5ecc58b2ce634cc2e4cb1dec1af6c49f9eb814220e3a4", Published117Files),
        new(Published120Version, "soda-scanner-runtime-18-rc8-16-local-20261016-win-x64.zip", 131763326L, "7bc5d50172d66760ff1d94b1ebd8982101122b756fb2932040d583a0139798e1", Published120Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-17-local-20261017", "soda-scanner-runtime-18-rc8-17-local-20261017-win-x64.zip", 131763927L, "a3d7a40cc2b4e8db3dd3e9f3a8426072add4e1bb7fead05aeadfcb064b7aa259", Published121Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-18-local-20261019", "soda-scanner-runtime-18-rc8-18-local-20261019-win-x64.zip", 131765600L, "eb6826e61862c29eab04224840635260c56d5f3bfa32bb3804976870febe2d53", Published122Files),
        new(Published123Version, "soda-scanner-runtime-18-rc8-19-local-20261021-win-x64.zip", 131766335L, "8f4deb7677ee03f70747295d3021a6d8b510e2e4219470e27a610a12065e650c", Published123Files),
        new(Published124Version, "soda-scanner-runtime-18-rc8-20-local-20261023-win-x64.zip", 131767971L, "f13f01330ac583eb19cceb5763ae74e743a311e137e7d43fc6ee9fb419986b00", Published124Files),
        new(Published125Version, "soda-scanner-runtime-18-rc8-21-local-20261023-win-x64.zip", 131768225L, "4bd82e579f72dde9d90655bf648649f904e015632093622a0350c38a75ebd1df", Published125Files),
        new(Published126Version, "soda-scanner-runtime-18-rc8-22-local-20261023-win-x64.zip", 131774037L, "776771c11a8b388dafb2e4987543c8824c075abce9aed8d7c9c73d265337b262", Published126Files),
        new(Delivered127Version, "soda-scanner-runtime-18-rc8-23-local-20261026-win-x64.zip", 131774786L, "b586f83f1fcf703694d540aca371134e441c8ba231392ee03e9f1b490a54c308", Delivered127Files),
        new(Delivered128Version, "soda-scanner-runtime-18-rc8-24-local-20261026-win-x64.zip", 131775243L, "d32b3347924902b7d825eb781bbf7424e5c878125c0ced96f211d6744b90de3b", Delivered128Files),
        new(Delivered129Version, "soda-scanner-runtime-18-rc8-25-local-20261027-win-x64.zip", 131775944L, "2b91b4011103d3438ed74b8a4429c4cffd5ba0f7524bd5acbdab8e21e0030cba", Delivered129Files),
        new(Published131Version, "soda-scanner-runtime-18-rc8-26-local-20261027-win-x64.zip", 131775890L, "ddbca8ede47d8928f7c398ae31c00b0e1c1d42cf75243c7c9e5f2d46bd096a87", Published131Files),
        new(Published132Version, "soda-scanner-runtime-18-rc8-27-local-20261128-win-x64.zip", 131790959L, "83f48afe376d6aea5e1fffc696a9f96c4710fe5a4369dc509489866a5d568c93", Published132Files),
        new(Published133Version, "soda-scanner-runtime-18-rc8-28-local-20261202-win-x64.zip", 131791574L, "b15aaaf74e37ad27490055b4ba3b6a5b325098891f71d47a3cb4dc9dbb6f2de4", Published133Files),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-29-local-20261211", "soda-scanner-runtime-18-rc8-29-local-20261211-win-x64.zip", 131795005L, "290bfa6bf7638d9bf04241d46310bb7127a7271c4dd3ad07a811a1213f79859a", Load("runtime-files-1.3.5.json")),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-30-local-20261213", "soda-scanner-runtime-18-rc8-30-local-20261213-win-x64.zip", 131798407L, "afa21c272928ac59e17aad4fdb1706fd977361ab6cc8b763d25652f1e8b30c66", Load("runtime-files-1.3.6.json")),
        new("soda-scanner-zzz-next-ppocrv6-18-rc8-31-local-20261213", "soda-scanner-runtime-18-rc8-31-local-20261213-win-x64.zip", 131798314L, "ddfc3b25e05cfb349f12886cc16760c44eeb1c4f0e1bc7343e41f5b3dea05a87", Load("runtime-files-1.3.7.json")),
        new(Published139Version, "soda-scanner-runtime-18-rc8-32-local-20261215-win-x64.zip", 131884242L, "a31a1abe138e47f517cf18a57d499e2c428da3387968d73f012e1556e36050cc", Load("runtime-files-1.3.9.json")),
        new(Candidate140Version, "soda-scanner-runtime-18-rc8-35-local-20261219-win-x64.zip", 131866582L, "4891950ced46a706c2a2bfb3bed9d5063213d0394a1ce44deba9c8b308ea422a", Load("runtime-files-1.4.0.json")),
        new(Published141Version, "soda-scanner-runtime-18-rc8-36-local-20261219-win-x64.zip", 142488695L, "47b0dd4152e857a98208a6bfda2581227eeed18e5871e6304a35b8278f9c0ed0", Load("runtime-files-1.4.1.json")),
        new(Candidate142Version, "soda-scanner-runtime-18-rc8-37-local-20261220-win-x64.zip", 142489185L, "00cb3312b617f774b17d0340c924b0bbf5b2ac3ea5d44e354f4df28af1e5fb86", Load("runtime-files-1.4.2.json")),
        new(Published144Version, "soda-scanner-runtime-18-rc8-41-local-20261221-win-x64.zip", 142504144L, "bf21325bb357106b1c889f03bb83d685b1142ab6bece0d60ea594a8b9f0da51e", Load("runtime-files-1.4.4.json")),
        new(Published150Version, "soda-scanner-runtime-18-rc8-47-local-20261226-win-x64.zip", 137147214L, "2d144d7b30541a8817c7e4024475002dbe24f76846bc79c588e246f5a62ff4be", Load("runtime-files-1.5.0.json")),
        new(Published151Version, "soda-scanner-runtime-18-rc8-48-local-20261228-win-x64.zip", 137149055L, "7fd20f69835029381a283523f082b32f99b56efb3fa2cb67c05215f53cc77194", Load("runtime-files-1.5.1.json")),
        new(Candidate152Version, "soda-scanner-runtime-18-rc8-50-local-20261230-win-x64.zip", 137175184L, "103502e59a8063a5411684b885ac2c57768561592315c6c1c4befb3b70e68326", Load("runtime-files-1.5.2.json")),
        new(Candidate149Version, "soda-scanner-runtime-18-rc8-46-local-20261226-win-x64.zip", 142511049L, "607d743e63b0fce7fb8c6e6bc3f7ea1f36ba4359237f54dd3a77043c4afd0a8c", Load("runtime-files-1.4.9.json")),
        new(Published148Version, "soda-scanner-runtime-18-rc8-45-local-20261223-win-x64.zip", 142510507L, "1d553435e2c7b976c279a835748ddd6c1dd75d93224c5cf23e55ac352f214e18", Load("runtime-files-1.4.8.json")),
        new(Published147Version, "soda-scanner-runtime-18-rc8-44-local-20261222-win-x64.zip", 142507342L, "40bf25475b8053fae99263edfd12a7ff4bbc4fb2ac78bbdcc6b7b5cc963df7db", Load("runtime-files-1.4.7.json")),
        new(Published146Version, "soda-scanner-runtime-18-rc8-43-local-20261221-win-x64.zip", 142504872L, "bff8f819e6cabb6c1e9b7a528e50213992de3c2c554f3687a23292a804fb55ac", Load("runtime-files-1.4.6.json")),
        new(Published145Version, "soda-scanner-runtime-18-rc8-42-local-20261221-win-x64.zip", 142504674L, "575467ca10a2ac3adf3052877842ae41b240d3f91db528cf28b67e2a053d1b02", Load("runtime-files-1.4.5.json")),
        new(Published143Version, "soda-scanner-runtime-18-rc8-40-local-20261220-win-x64.zip", 142499683L, "71dee9b89191d70315160282605ceda3e80d578016e3c56808db21887526abc6", Load("runtime-files-1.4.3.json")),
    };

    public static IReadOnlyList<HistoricalRuntimePackage> AllPackages { get; } = Packages
        .Append(new HistoricalRuntimePackage(ScannerConstants.LockedRuntimeVersion, ScannerConstants.LockedAssetName, ScannerConstants.LockedAssetSize, ScannerConstants.LockedAssetSha256, RuntimeCatalog.Files))
        .ToList();

    public static IReadOnlyList<RuntimeFile> AllDistinctFiles { get; } = AllPackages
        .SelectMany(p => p.Files)
        .DistinctBy(f => (f.Path, f.Size, f.Sha256))
        .ToList();

    public static IReadOnlyList<RuntimeFile> AllHelperFiles { get; } = AllDistinctFiles
        .Where(f => f.Path.StartsWith("helper\\", StringComparison.OrdinalIgnoreCase))
        .ToList();

    public static IReadOnlyList<UninstallerStubIdentity> KnownStubs { get; } = LoadKnownStubs();

    private static IReadOnlyList<UninstallerStubIdentity> LoadKnownStubs()
    {
        var assembly = typeof(LegacyRuntimeCatalog).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("historical-stubs.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("historical_stubs_resource_missing");
        var entries = JsonSerializer.Deserialize<UninstallerStubIdentity[]>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("historical_stubs_deserialization_failed");
        return entries;
    }

    private static RuntimeFile[] Load(string fileName = "runtime-files-1.0.8.json")
    {
        var assembly = typeof(LegacyRuntimeCatalog).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(name => name.EndsWith(fileName, StringComparison.Ordinal)))!;
        return JsonSerializer.Deserialize<RuntimeFile[]>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }
}
