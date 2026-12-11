namespace Soda.Scanner.Core;

public static class ScannerConstants
{
    public const string LockedRuntimeVersion = "soda-scanner-zzz-next-ppocrv6-18-rc8-29-local-20261211";
    public const string LockedReleaseTag = "scanner-runtime-v18.0.0-rc.8.29-local.20261211";
    public const string LockedAssetName = "soda-scanner-runtime-18-rc8-29-local-20261211-win-x64.zip";
    public const long LockedAssetSize = 131795005L;
    public const string LockedAssetSha256 = "290bfa6bf7638d9bf04241d46310bb7127a7271c4dd3ad07a811a1213f79859a";

    public const string DisplayName = "Soda Terminal · 画面扫描";
    public const string DisplayVersion = "1.3.4";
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

    public static string GetDefaultManagedRoot()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "SodaTerminal", "Scanner");
    }
}
