using System.Reflection;
using Soda.Scanner.Core;

namespace Soda.Scanner.Setup;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        args = NativeUi.Configure(args, args.Contains("--test-mode", StringComparer.OrdinalIgnoreCase));
        ApplicationConfiguration.Initialize();

        var silent = false;
        var testMode = false;
        var noLaunch = false;
        var uninstall = false;
        var verifyOnly = false;
        string? installRoot = null;
        string publicOrigin = ScannerConstants.DefaultPublicOrigin;
        string? overrideArchive = null;
        string? renderPreview = null;
        string previewState = "initial";
        float? previewScale = null;
        bool previewDetails = false;
        string faultInjection = "none";

        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.Equals("--silent", StringComparison.OrdinalIgnoreCase)) silent = true;
            else if (arg.Equals("--test-mode", StringComparison.OrdinalIgnoreCase)) testMode = true;
            else if (arg.Equals("--no-launch", StringComparison.OrdinalIgnoreCase)) noLaunch = true;
            else if (arg.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)) uninstall = true;
            else if (arg.Equals("--verify-only", StringComparison.OrdinalIgnoreCase)) verifyOnly = true;
            else if (arg.Equals("--install-root", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                installRoot = args[++i];
            }
            else if (arg.Equals("--public-origin", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                publicOrigin = args[++i];
            }
            else if (arg.Equals("--offline-archive", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                overrideArchive = args[++i];
            }
            else if (arg == "--fault-injection" && i + 1 < args.Length) faultInjection = args[++i];
            else if (arg == "--render-preview" && i + 1 < args.Length) renderPreview = args[++i];
            else if (arg == "--preview-state" && i + 1 < args.Length) previewState = args[++i];
            else if (arg == "--preview-scale" && i + 1 < args.Length) previewScale = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (arg == "--preview-details") previewDetails = true;
        }

        if (string.IsNullOrWhiteSpace(installRoot))
        {
            installRoot = ScannerConstants.GetDefaultManagedRoot();
        }
        installRoot = Path.GetFullPath(installRoot);
        try
        {
            installRoot = FileSystemSafety.ValidateRoot(installRoot, testMode);
            if (!testMode && overrideArchive != null) throw new InvalidOperationException("test_archive_override_forbidden");
            if (renderPreview != null)
            {
                if (!testMode || !Path.GetFullPath(renderPreview).EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("test_preview_required");
                FileSystemSafety.AssertSafePath(installRoot, renderPreview);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(renderPreview))!);
                using var preview = new InstallerForm(installRoot, publicOrigin, testMode, true, overrideArchive, autoInstallEnabled: false);
                preview.ShowInTaskbar = false;
                preview.StartPosition = FormStartPosition.Manual;
                preview.Location = new System.Drawing.Point(-32000, -32000);
                preview.Opacity = 0;
                preview.ApplyRenderFixture(previewState);
                preview.Show();
                if (previewScale.HasValue)
                {
                    if (previewScale is not (1f or 1.25f or 1.5f or 2f)) throw new InvalidOperationException("test_preview_scale_invalid");
                    var ratio = previewScale.Value / (preview.DeviceDpi / 96f);
                    preview.Scale(new System.Drawing.SizeF(ratio, ratio));
                }
                if (previewDetails) preview.ToggleDetails();
                preview.Update();
                using var bitmap = new System.Drawing.Bitmap(preview.Width, preview.Height);
                preview.DrawToBitmap(bitmap, new System.Drawing.Rectangle(System.Drawing.Point.Empty, preview.Size));
                bitmap.Save(renderPreview, System.Drawing.Imaging.ImageFormat.Png);
                return 0;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            if (!silent && renderPreview == null) MessageBox.Show(NativeUi.Text("安装目录不可用，请检查后重试。", "The installation folder is unavailable. Check it and try again."), NativeUi.Text("画面扫描", "Screen Scan"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }

        // Verification-only action
        if (verifyOnly)
        {
            try
            {
                Stream stream;
                if (!string.IsNullOrEmpty(overrideArchive) && File.Exists(overrideArchive))
                {
                    stream = File.OpenRead(overrideArchive);
                }
                else
                {
                    stream = SetupResources.OpenArchive();
                }

                using (stream)
                {
                    var len = stream.Length;
                    var hash = Sha256Util.ComputeStreamSha256(stream);
                    Console.WriteLine($"Embedded Asset Size: {len} (Expected: {ScannerConstants.LockedAssetSize})");
                    Console.WriteLine($"Embedded Asset SHA256: {hash} (Expected: {ScannerConstants.LockedAssetSha256})");

                    if (len != ScannerConstants.LockedAssetSize || !string.Equals(hash, ScannerConstants.LockedAssetSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        Console.Error.WriteLine("Verification failed: Size or Hash mismatch.");
                        return 1;
                    }
                    Console.WriteLine("VERIFY_SUCCESS");
                    return 0;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Verification failed: {ex.Message}");
                return 2;
            }
        }

        // Silent execution
        if (silent)
        {
            if (uninstall)
            {
                try
                {
                    var res = UninstallEngine.ExecuteUninstall(installRoot, testMode, msg => Console.WriteLine(msg), SetupResources.UninstallerHash());
                    Console.WriteLine(res.Message);
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"Uninstall error: {ex.Message}");
                    return 2;
                }
            }
            else
            {
                var diagnostics = new InstallerDiagnostics();
                try
                {
                        var res = InstallEngine.ExecuteInstall(
                        installRoot,
                        publicOrigin,
                        offlineArchiveStreamProvider: () => SetupResources.OpenArchive(overrideArchive),
                        uninstallStubStreamProvider: SetupResources.OpenUninstaller,
                        testMode: testMode,
                        noLaunch: noLaunch,
                        progressCallback: (msg, percent) =>
                        {
                            Console.WriteLine($"[{percent}%] {msg}");
                        }, faultInjection: faultInjection, phaseCallback: diagnostics.Phase
                    );
                    Console.WriteLine(res.Message);
                    return 0;
                }
                catch (Exception ex)
                {
                    var report = diagnostics.Failure(ex);
                    InstallerDiagnostics.Save(installRoot, report);
                    Console.Error.WriteLine("Install error: " + report.Code);
                    return 2;
                }
            }
        }

        // Interactive GUI execution
        var form = new InstallerForm(installRoot, publicOrigin, testMode, noLaunch, overrideArchive);
        Application.Run(form);
        return 0;
    }
}
