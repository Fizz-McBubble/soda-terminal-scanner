namespace Soda.Scanner.Core;

public static class ScannerConstants
{
    public const string LockedRuntimeVersion = "soda-scanner-zzz-next-ppocrv6-18-rc8-41-local-20261221";
    public const string LockedReleaseTag = "scanner-runtime-v18.0.0-rc.8.41-local.20261221";
    public const string LockedAssetName = "soda-scanner-runtime-18-rc8-41-local-20261221-win-x64.zip";
    public const long LockedAssetSize = 142504144L;
    public const string LockedAssetSha256 = "bf21325bb357106b1c889f03bb83d685b1142ab6bece0d60ea594a8b9f0da51e";

    public const string DisplayName = "Soda Terminal · 画面扫描";
    public const string DisplayVersion = "1.4.4";
    public const string Publisher = "Soda Terminal";
    public const string UninstallRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SodaTerminalScanner";
    public const string ProtocolRegistryKeyPath = @"Software\Classes\soda-terminal-scanner";

    public const string DefaultPublicOrigin = "https://sodaterminal.com";
    public static readonly string[] AllowedOrigins = new[]
    {
        "https://sodaterminal.com",
        "http://127.0.0.1:5173"
    };

    public const string HelperExecutableRelative = @"helper\ZZZ-Scanner-Helper.exe";
    public const string UninstallExecutableName = "uninstall.exe";

    public static Soda.Installation.ManagedInstallLocation Location { get; } = new(Soda.Installation.ManagedInstallLocation.Scanner);
    public static string GetDefaultManagedRoot() => Location.Root;
}
