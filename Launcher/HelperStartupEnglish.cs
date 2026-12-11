namespace ZZZScannerHelper;

// A desktop projection of the existing failure code. Wire reports and log data retain their original contract.
internal static class HelperStartupEnglish
{
    internal static (string Title, string Text) Present(HelperErrorMessage error, string logDirectory)
    {
        var (title, remedy) = error.Code switch
        {
            "unsupported_os" => ("Windows version is unsupported", "Use Windows 10 version 1809 or later."),
            "unsupported_arch" => ("System architecture is unsupported", "Use x64 Windows 10 or 11."),
            "cache_unwritable" => ("Scanner folder is not writable", "Check folder permissions and Windows Controlled Folder Access."),
            "disk_insufficient" => ("Insufficient disk space", "Free space on the system drive and retry."),
            "manifest_unreachable" => ("Scanner version information is unavailable", "Check your connection and retry."),
            "manifest_invalid" => ("Scanner version information could not be verified", "Download a new copy of the installer."),
            "download_failed" => ("Scanner download failed", "Check your connection and retry. The Helper can try an alternate download location."),
            "package_corrupt" => ("Scanner package could not be verified", "Use the setup app to download and repair Screen Scan."),
            "install_access_denied" => ("Scanner setup was denied access", "Check Windows Controlled Folder Access and repair the installation."),
            "soda_runtime_not_ready" or "runtime_repair_required" => ("Scanner components need repair", "Repair Screen Scan from the Soda Terminal download page."),
            "uac_cancelled" => ("Administrator permission was cancelled", "If the game is running as administrator, approve the prompt and try again."),
            "native_dependency_missing" => ("Scanner components are missing", "Use the setup app to download and repair Screen Scan."),
            "child_exited" => ("The scanner stopped during startup", "Review the logs and try again."),
            "child_handshake_timeout" => ("The scanner did not start in time", "Review the logs and try again."),
            "port_in_use" => ("The Scanner Helper port is in use", "Close a verified duplicate Helper. If the problem continues, restart Windows and retry."),
            "listener_access_denied" => ("The Scanner Helper cannot listen on this computer", "Ask your administrator about restrictions on 127.0.0.1:43127. Keep security protection enabled."),
            _ => ("The Scanner Helper could not start", "Try again. If the problem continues, open the logs and include the diagnostic ID in your report.")
        };
        var text = $"{remedy}\n\nDiagnostic code: {error.Code}\nDiagnostic ID: {error.DiagnosticId}\nLogs: {logDirectory}";
        return (title, text);
    }
}
