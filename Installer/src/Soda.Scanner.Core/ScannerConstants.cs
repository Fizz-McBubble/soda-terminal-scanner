namespace Soda.Scanner.Core;

public static class ScannerConstants
{
    public const string LockedRuntimeVersion = "soda-scanner-zzz-next-ppocrv6-18-rc8-47-local-20261226";
    public const string LockedReleaseTag = "scanner-runtime-v18.0.0-rc.8.47-local.20261226";
    public const string LockedAssetName = "soda-scanner-runtime-18-rc8-47-local-20261226-win-x64.zip";
    public const long LockedAssetSize = 137147214L;
    public const string LockedAssetSha256 = "2d144d7b30541a8817c7e4024475002dbe24f76846bc79c588e246f5a62ff4be";

    public const string DisplayName = "Soda Terminal · 画面扫描";
    public const string DisplayVersion = "1.5.0";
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
