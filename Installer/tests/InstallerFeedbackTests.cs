using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using Soda.Scanner.Core;
using Soda.Scanner.Setup;

internal static class InstallerFeedbackTests
{
    internal static int Run(string outputRoot)
    {
        var root = FileSystemSafety.ValidateRoot(outputRoot, true);
        Directory.CreateDirectory(root);
        var checks = new List<string>();
        var uiRoot = Path.Combine(root, "ui-" + Guid.NewGuid().ToString("N"));
        void Check(bool value, string name) { if (!value) throw new Exception(name); checks.Add(name); }
        try
        {
            Check(InstallerFeedback.Classify(new IOException(@"private C:\account\unrecognized-error")) == "installer_local_operation_failed", "unknown_error_is_generic");
            Check(InstallerFeedback.Classify(new UnauthorizedAccessException("private")) == "installer_access_denied", "access_denial_classified_by_type");
            Check(InstallerFeedback.Classify(new IOException("runtime_file_verification_failed")) == "runtime_file_identity_mismatch", "runtime_identity_exact_match");
            Check(InstallerFeedback.Classify(new IOException("scanner_start_menu_conflict")) == "scanner_registration_conflict", "registration_exact_match");
            Check(InstallerFeedback.Classify(new IOException("setup_asset_prepare_timeout")) == "setup_asset_prepare_timeout", "preparation_timeout_exact_match");
            var report = InstallerFeedback.Create("private unknown stage", "private unknown code", long.MaxValue);
            Check(report.Stage == "failed" && report.Code == "installer_local_operation_failed" && report.DurationMs == 3600000, "finite_bounded_projection");
            Check(report.Tool == "screen_scanner_installer" && report.InstallerVersion == ScannerConstants.DisplayVersion && report.Attempts.Length == 0, "actual_product_identity_offline_attempts");
            Check(Guid.TryParse(report.ReportId, out _), "report_id_is_uuid");
            var url = InstallerFeedback.LaunchUrl(report);
            Check(url.StartsWith(InstallerFeedback.FeedbackPage, StringComparison.Ordinal), "fixed_website_fragment");
            Check(Uri.UnescapeDataString(url[(url.IndexOf('#') + 1)..]) == InstallerFeedback.Serialize(report), "fragment_roundtrip_no_query");
            var previousLocale = Environment.GetEnvironmentVariable("SODA_NATIVE_UI_LANGUAGE");
            try
            {
                var forwarded = NativeUi.Configure(["--lang", "en", "--test-mode"]);
                var englishUrl = new Uri(InstallerFeedback.LaunchUrl(report));
                Check(forwarded.SequenceEqual(new[] { "--test-mode" }) && englishUrl.Query == "?lang=en", "native_english_feedback_uses_web_locale");
                Check(Uri.UnescapeDataString(englishUrl.Fragment[1..]) == InstallerFeedback.Serialize(report), "native_english_feedback_keeps_exact_json");
                Check(ProcessHelper.WorkspaceStartInfo(ScannerConstants.DefaultPublicOrigin).FileName.EndsWith("/system/scanner?lang=en", StringComparison.Ordinal), "english_workspace_preserves_selected_language");
            }
            finally
            {
                NativeUi.Configure(["--lang", "zh-CN"]);
                Environment.SetEnvironmentVariable("SODA_NATIVE_UI_LANGUAGE", previousLocale);
            }
            Check(InstallerDiagnostics.Save(root, report), "safe_local_diagnostic_saved");
            using (var parsed = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "installer-diagnostics", "latest.json"))))
            {
                var names = parsed.RootElement.EnumerateObject().Select(property => property.Name).Order().ToArray();
                Check(names.SequenceEqual(new[] { "schema", "tool", "reportId", "installerVersion", "stage", "code", "durationMs", "attempts" }.Order()) &&
                    parsed.RootElement.GetProperty("attempts").GetArrayLength() == 0, "diagnostic_contains_only_contract_fields");
            }
            var diagnostics = new InstallerDiagnostics(); diagnostics.Phase("copy"); diagnostics.Phase("private unknown stage");
            Check(diagnostics.Failure(new IOException("private unknown error")).Stage == "copy", "unknown_phase_does_not_replace_known_phase");
            foreach (var callbackThrows in new[] { false, true })
            {
                var phases = new List<string>();
                var rejected = false;
                try
                {
                    InstallEngine.ExecuteInstall(Path.Combine(uiRoot, "phase-" + callbackThrows), ScannerConstants.DefaultPublicOrigin,
                        () => new MemoryStream("synthetic invalid archive"u8.ToArray()), () => new MemoryStream(), testMode: true, noLaunch: true,
                        phaseCallback: phase => { phases.Add(phase); if (callbackThrows) throw new Exception("synthetic diagnostic callback failure"); });
                }
                catch (InvalidOperationException error) when (error.Message == "runtime_asset_identity_mismatch") { rejected = true; }
                Check(rejected && phases.SequenceEqual(new[] { "prepare", "payload_verify" }), "phase_callback_preserves_engine_rejection_" + callbackThrows);
            }

            Exception? threadError = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var originalLocale = Environment.GetEnvironmentVariable("SODA_NATIVE_UI_LANGUAGE");
                    try
                    {
                        NativeUi.Configure(["--lang", "en"]);
                        string? copiedEnglish = null;
                        var englishRoot = Path.Combine(uiRoot, "english");
                        using var englishForm = new InstallerForm(englishRoot, ScannerConstants.DefaultPublicOrigin,
                            true, true, null, false,
                            testUninstall: () => Task.FromResult(new UninstallResult { Success = true, Message = "Uninstalled. Scan results were kept." }),
                            testConfirmUninstall: () => true,
                            testOpenFeedback: _ => false,
                            testCopyFeedback: url => { copiedEnglish = url; return true; });
                        englishForm.ShowInTaskbar = false; englishForm.StartPosition = FormStartPosition.Manual;
                        englishForm.Location = new Point(-32000, -32000); englishForm.Opacity = 0; englishForm.Show();
                        Check(englishForm.Text == "Soda Terminal · Screen Scan" && Button(englishForm, "Install")?.Visible == true, "native_english_screen_scan_setup_controls");
        var details = englishForm.Controls.OfType<Panel>().Single().Controls.OfType<Soda.Installation.InstallDetails>().Single();
        Check(details.VerticalScroll.Visible == false, "short_english_scanner_details_fit");
        var initial = details.Text;
        details.Text = string.Join("\r\n", Enumerable.Repeat("Diagnostic message", 12));
        Check(details.VerticalScroll.Visible, "overflow_can_scroll");
        details.Text = initial;
        Check(details.VerticalScroll.Visible == false, "short_details_reclaim_width");
                        Capture(englishForm, Path.Combine(root, "screen-scan-en-setup.png"));
                        englishForm.ApplyRenderFixture("error");
                        Capture(englishForm, Path.Combine(root, "screen-scan-en-error.png"));
                        Button(englishForm, "Installation feedback")!.PerformClick();
                        Check(copiedEnglish is not null && new Uri(copiedEnglish).Query == "?lang=en", "english_native_feedback_button_copies_locale_link");
                        englishForm.ApplyRenderFixture("repair");
                        Button(englishForm, "Uninstall")!.PerformClick();
                        Pump(() => Button(englishForm, "Done")?.Enabled == true);
                        Capture(englishForm, Path.Combine(root, "screen-scan-en-uninstall.png"));
                        Check(!Button(englishForm, "Uninstall")!.Visible, "english_native_uninstall_completion_controls");
                    }
                    finally
                    {
                        NativeUi.Configure(["--lang", "zh-CN"]);
                        Environment.SetEnvironmentVariable("SODA_NATIVE_UI_LANGUAGE", originalLocale);
                    }
                    var upgradeRoot = Path.Combine(uiRoot, "screen-scan");
                    Directory.CreateDirectory(Path.Combine(upgradeRoot, "versions"));
                    PointerStore.WritePointerAtomic(Path.Combine(upgradeRoot, "active.json"),
                        new PointerInfo { Version = LegacyRuntimeCatalog.Version, Path = Path.Combine(upgradeRoot, "versions", LegacyRuntimeCatalog.Version) });
                    using (var upgrade = new InstallerForm(upgradeRoot, ScannerConstants.DefaultPublicOrigin, true, true, null, false))
                    {
                        upgrade.ShowInTaskbar = false; upgrade.StartPosition = FormStartPosition.Manual;
                        upgrade.Location = new Point(-32000, -32000); upgrade.Opacity = 0; upgrade.Show();
                        var pane = upgrade.Controls.OfType<Panel>().Single();
                        var row = pane.Controls.OfType<Soda.Installation.InstallLocationRow>().Single();
                        Check(!row.Choosing && !row.Controls.OfType<TextBoxBase>().Any() && row.Controls.OfType<Button>().Count(b => b.Visible) == 2,
                            "readonly_upgrade_location_actions");
                        Check(Button(upgrade, "升级安装")?.Visible == true, "upgrade_shows_primary_action");
                        Capture(upgrade, Path.Combine(root, "screen-scan-upgrade.png"));
                    }
                    foreach (var (scale, priorInstallation) in new[] { (1f, false), (1.5f, false), (2f, false), (2f, true) })
                    {
                        var scenario = Path.Combine(uiRoot, "feedback-" + scale.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + priorInstallation);
                        if (priorInstallation) Directory.CreateDirectory(Path.Combine(scenario, "versions"));
                        var installs = 0; var browserCalls = 0; var clipboardCalls = 0; var saveCalls = 0;
                        var recoverySucceeds = true;
                        string? openedUrl = null, copiedUrl = null, exportedJson = null;
                        using var form = new InstallerForm(scenario, ScannerConstants.DefaultPublicOrigin, true, true, null, true,
                            _ => ++installs == 1 ? Task.FromException<InstallResult>(new IOException(@"private C:\account\failure"))
                                : Task.FromResult(new InstallResult { Success = true, Message = "synthetic installed" }),
                            testOpenFeedback: target => { browserCalls++; openedUrl = target; return false; },
                            testCopyFeedback: target => { clipboardCalls++; copiedUrl = target; return recoverySucceeds; },
                            testSaveFeedback: text => { saveCalls++; exportedJson = text; return recoverySucceeds; });
                        form.ShowInTaskbar = false; form.StartPosition = FormStartPosition.Manual;
                        form.Location = new Point(-32000, -32000); form.Opacity = 0; form.Show();
                        if (priorInstallation) { Application.DoEvents(); Button(form, "修复安装")!.PerformClick(); }
                        Pump(() => Button(form, "重试")?.Enabled == true);
                        Check(browserCalls == 0 && clipboardCalls == 0 && saveCalls == 0, "no_automatic_feedback_" + scale);
                        var panel = form.Controls.OfType<Panel>().Single();
                        var detail = panel.Controls.OfType<Soda.Installation.InstallDetails>().Single();
                        Check(!detail.Text.Contains("private") && detail.Text.Contains("尚未发送"), "safe_failure_detail_" + scale);
                        var local = JsonSerializer.Deserialize<InstallerFeedbackReport>(File.ReadAllText(Path.Combine(scenario, "installer-diagnostics", "latest.json")))!;
                        Check(local.Code == "installer_local_operation_failed", "safe_failure_projection_" + scale);
                        form.Scale(new SizeF(scale / (form.DeviceDpi / 96f), scale / (form.DeviceDpi / 96f)));
                        var buttons = form.Controls.OfType<Button>().Where(button => button.Visible).OrderBy(button => button.Left).ToArray();
                        Check(buttons.Length == (priorInstallation ? 4 : 3) && buttons.Select(button => button.Top).Distinct().Count() == 1, "compact_failure_row_" + scale);
                        Check(buttons.All(button => Math.Abs(button.Height - 42 * scale) <= 1), "42px_buttons_" + scale);
                        Check(buttons.All(button => button.Left >= 0 && button.Right <= form.ClientSize.Width && button.Bottom <= form.ClientSize.Height), "buttons_not_clipped_" + scale);
                        Check(buttons.Zip(buttons.Skip(1)).All(pair => pair.First.Right <= pair.Second.Left), "buttons_do_not_overlap_" + scale);
                        Check(detail.Right <= panel.Width && detail.Bottom <= panel.Height, "details_not_clipped_" + scale);
                        using (var bitmap = new Bitmap(form.Width, form.Height))
                        { form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size)); bitmap.Save(Path.Combine(root, "feedback-error-" + scale + (priorInstallation ? "-repair" : "") + ".png")); }
                        Button(form, "反馈安装问题")!.PerformClick(); Application.DoEvents();
                        Check(browserCalls == 1 && clipboardCalls == 1 && copiedUrl == openedUrl &&
                            detail.Text.Contains("已复制反馈链接") && detail.Text.Contains("尚未发送"),
                            "browser_failure_copies_reopenable_link_" + scale);
                        Check(form.Controls.OfType<Button>().Count(button => button.Visible) == buttons.Length,
                            "fallback_reuses_existing_button_row_" + scale);
                        form.ExportFeedback();
                        Check(clipboardCalls == 1 && saveCalls == 1 && copiedUrl == openedUrl, "explicit_copy_and_download_" + scale);
                        Check(exportedJson == InstallerFeedback.Serialize(local), "recovery_preserves_same_report_id_" + scale);
                        Check(detail.Text.Contains("诊断文件已保存") && !detail.Text.Contains("已发送"),
                            "download_does_not_claim_receipt_" + scale);
                        recoverySucceeds = false;
                        Button(form, "反馈安装问题")!.PerformClick();
                        Check(browserCalls == 2 && clipboardCalls == 2 && detail.Text.Contains("请启动浏览器后重试"),
                            "clipboard_failure_remains_recoverable_" + scale);
                        form.ExportFeedback(); Check(detail.Text.Contains("保存未完成") && exportedJson == InstallerFeedback.Serialize(local), "save_failure_preserves_report_" + scale);
                        Button(form, "重试")!.PerformClick(); Pump(() => Button(form, "完成")?.Enabled == true);
                        Check(!form.Controls.OfType<Button>().Any(button => button.Visible && (button.Text == "反馈安装问题" || button.Text == "复制 / 下载")), "retry_clears_stale_feedback_" + scale);
                    }
                    InstallerFormTests.Run(uiRoot, (name, action) => { action(); checks.Add(name); });
                }
                catch (Exception error) { threadError = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
            if (threadError is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(threadError).Throw();
            File.WriteAllText(Path.Combine(root, "installer-feedback-tests.json"), JsonSerializer.Serialize(new { exitCode = 0, passed = checks.Count, checks, actualInstall = false, registryWrites = 0, browserLaunches = 0, uploads = 0 }));
            Console.WriteLine("PASS scanner installer feedback " + checks.Count); return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(root, "installer-feedback-tests.json"), JsonSerializer.Serialize(new { exitCode = 1, passed = checks.Count, checks, error = error.ToString() }));
            Console.Error.WriteLine(error); return 1;
        }
    }
    private static void Capture(Form form, string path)
    {
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        bitmap.Save(path);
    }
    private static Button? Button(Form form, string text) => form.Controls.OfType<Button>().SingleOrDefault(button => button.Text == text);
    private static void Pump(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition()) { Application.DoEvents(); if (DateTime.UtcNow > deadline) throw new Exception("feedback_fixture_timeout"); Thread.Sleep(5); }
        Application.DoEvents();
    }
}
