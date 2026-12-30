namespace Soda.Scanner.Core;

public static class ScannerConstants
{
    public const string LockedRuntimeVersion = "soda-scanner-zzz-next-ppocrv6-18-rc8-51-local-20261230";
    public const string LockedReleaseTag = "scanner-runtime-v18.0.0-rc.8.51-local.20261230";
    public const string LockedAssetName = "soda-scanner-runtime-18-rc8-51-local-20261230-win-x64.zip";
    public const long LockedAssetSize = 137176290L;
    public const string LockedAssetSha256 = "fc67cc16334007270605aba48b789588e3c4c324f0f3f71d4bb37671bb37ce97";

    public const string DisplayName = "Soda Terminal · 画面扫描";
    public const string DisplayVersion = "1.5.3";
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
