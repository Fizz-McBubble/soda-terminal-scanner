namespace Soda.Scanner.Core;

public static class ScannerConstants
{
    public const string LockedRuntimeVersion = "soda-scanner-zzz-next-ppocrv6-18-rc8-28-local-20261202";
    public const string LockedReleaseTag = "scanner-runtime-v18.0.0-rc.8.28-local.20261202";
    public const string LockedAssetName = "soda-scanner-runtime-18-rc8-28-local-20261202-win-x64.zip";
    public const long LockedAssetSize = 131791574L;
    public const string LockedAssetSha256 = "b15aaaf74e37ad27490055b4ba3b6a5b325098891f71d47a3cb4dc9dbb6f2de4";

    public const string DisplayName = "Soda Terminal · 画面扫描";
    public const string DisplayVersion = "1.3.3";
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
