namespace Soda.Scanner.Core;

public static class InstallerStartup
{
    public static string? InstalledVersion(string root)
        => InstalledVersion(root, RegistryHelper.ReadUninstallIdentity());

    public static string? InstalledVersion(string root, RegistrySnapshot.KeySnapshot? productIdentity)
    {
        if (RegistrationIdentity.UninstallOwned(productIdentity, root))
            return productIdentity!.Values["DisplayVersion"].Value as string;
        var pointer = PointerStore.ReadValidated(Path.Combine(root, "active.json"), root);
        if (pointer?.Version == ScannerConstants.LockedRuntimeVersion) return ScannerConstants.DisplayVersion;
        if (pointer?.Version == LegacyRuntimeCatalog.Published144Version) return "1.4.4";
        if (pointer?.Version == LegacyRuntimeCatalog.Published150Version) return "1.5.0";
        if (pointer?.Version == LegacyRuntimeCatalog.Published151Version) return "1.5.1";
        if (pointer?.Version == LegacyRuntimeCatalog.Candidate152Version) return "1.5.2";
        if (pointer?.Version == LegacyRuntimeCatalog.Candidate149Version) return "1.4.9";
        if (pointer?.Version == LegacyRuntimeCatalog.Published148Version) return "1.4.8";
        if (pointer?.Version == LegacyRuntimeCatalog.Published147Version) return "1.4.7";
        if (pointer?.Version == LegacyRuntimeCatalog.Published146Version) return "1.4.6";
        if (pointer?.Version == LegacyRuntimeCatalog.Published145Version) return "1.4.5";
        if (pointer?.Version == LegacyRuntimeCatalog.Published143Version) return "1.4.3";
        if (pointer?.Version == LegacyRuntimeCatalog.Candidate142Version) return "1.4.2";
        if (pointer?.Version == LegacyRuntimeCatalog.Published141Version) return "1.4.1";
        if (pointer?.Version == LegacyRuntimeCatalog.Candidate140Version) return "1.4.0";
        // The 1.3.8 and 1.3.9 setups share the same runtime. Without a trusted
        // registration, recognize the earlier package only by its pinned uninstaller.
        if (pointer?.Version == LegacyRuntimeCatalog.Published139Version)
        {
            try
            {
                var file = new FileInfo(FileSystemSafety.SafePath(root, ScannerConstants.UninstallExecutableName));
                if (file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    var earlier = LegacyRuntimeCatalog.KnownStubs.FirstOrDefault(stub => stub.Version == "1.3.8");
                    if (earlier?.Size == file.Length && string.Equals(earlier.Sha256, Sha256Util.ComputeFileSha256(file.FullName), StringComparison.OrdinalIgnoreCase))
                        return earlier.Version;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            return "1.3.9";
        }
        if (pointer?.Version == LegacyRuntimeCatalog.Published133Version) return "1.3.3";
        if (pointer?.Version == LegacyRuntimeCatalog.Published132Version) return "1.3.2";
        if (pointer?.Version == LegacyRuntimeCatalog.Published131Version) return "1.3.1";
        if (pointer?.Version == LegacyRuntimeCatalog.Delivered129Version) return "1.2.9";
        if (pointer?.Version == LegacyRuntimeCatalog.Delivered128Version) return "1.2.8";
        if (pointer?.Version == LegacyRuntimeCatalog.Delivered127Version) return "1.2.7";
        if (pointer?.Version == LegacyRuntimeCatalog.Published126Version) return "1.2.6";
        if (pointer?.Version == LegacyRuntimeCatalog.Published125Version) return "1.2.5";
        if (pointer?.Version == LegacyRuntimeCatalog.Published124Version) return "1.2.4";
        if (pointer?.Version == LegacyRuntimeCatalog.Published123Version) return "1.2.3";
        if (pointer?.Version == LegacyRuntimeCatalog.Published117Version) return "1.1.7";
        // Runtime identity is shared by multiple product releases. Without a
        // trusted product registration it can prove only the first shipped version.
        if (pointer?.Version == LegacyRuntimeCatalog.Published120Version) return "1.2.0";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-17-local-20261017") return "1.2.1";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-18-local-20261019") return "1.2.2";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-14-local-20261011") return "1.1.4";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-13-local-20261011") return "1.1.3";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-12-local-20261011") return "1.1.2";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-11-local-20261011") return "1.1.1";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-10-local-20261011") return "1.0.10";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-9-local-20261011") return "1.0.9";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-8") return "1.0.8";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-7") return "1.0.7";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-6") return "1.0.6";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-5") return "1.0.5";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-4") return "1.0.2";
        if (pointer?.Version == "soda-scanner-zzz-next-ppocrv6-18-rc8-3") return "1.0.0";
        return null;
    }
    // Even incomplete or unfamiliar contents can belong to a previous installation.
    // Inspect only the root entries; never read user results or follow child links.
    public static bool HasInstallationTraces(string installRoot, bool registrationExists)
    {
        if (registrationExists) return true;
        try
        {
            if (File.Exists(installRoot)) return true;
            return Directory.Exists(installRoot) && Directory.EnumerateFileSystemEntries(installRoot).Any();
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }
}
