namespace Soda.Scanner.Core;

public static class ScannerConstants
{
    public const string LockedRuntimeVersion = "soda-scanner-zzz-next-ppocrv6-18-rc8-36-local-20261219";
    public const string LockedReleaseTag = "scanner-runtime-v18.0.0-rc.8.36-local.20261219";
    public const string LockedAssetName = "soda-scanner-runtime-18-rc8-36-local-20261219-win-x64.zip";
    public const long LockedAssetSize = 142488695L;
    public const string LockedAssetSha256 = "47b0dd4152e857a98208a6bfda2581227eeed18e5871e6304a35b8278f9c0ed0";

    public const string DisplayName = "Soda Terminal · 画面扫描";
    public const string DisplayVersion = "1.4.1";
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
