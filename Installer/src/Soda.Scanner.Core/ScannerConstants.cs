namespace Soda.Scanner.Core;

public static class ScannerConstants
{
    public const string LockedRuntimeVersion = "soda-scanner-zzz-next-ppocrv6-18-rc8-31-local-20261213";
    public const string LockedReleaseTag = "scanner-runtime-v18.0.0-rc.8.31-local.20261213";
    public const string LockedAssetName = "soda-scanner-runtime-18-rc8-31-local-20261213-win-x64.zip";
    public const long LockedAssetSize = 131798314L;
    public const string LockedAssetSha256 = "ddfc3b25e05cfb349f12886cc16760c44eeb1c4f0e1bc7343e41f5b3dea05a87";

    public const string DisplayName = "Soda Terminal · 画面扫描";
    public const string DisplayVersion = "1.3.7";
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
