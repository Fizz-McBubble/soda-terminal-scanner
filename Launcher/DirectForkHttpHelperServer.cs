using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZZZScannerHelper;

internal static partial class Program
{
    // Production player transport: HTTP/SSE owns the verified fork CLI directly.
    // The historical BrowserSession/ManagedScannerProcess remains audit-only and is not called.
    private sealed partial class DirectForkHttpHelperServer : IDisposable
    {
        private const int Port = 43127;
        private readonly HttpListener _listener = new();
        private readonly ScannerHostLifetime _lifetime = new();
        private object _gate => _lifetime.Idle.Gate;
        private readonly ScannerPairingStore _pairings = new();
        private readonly Dictionary<HttpListenerResponse, string> _eventClients = [];
        private readonly Dictionary<HttpListenerResponse, SemaphoreSlim> _eventWriteGates = [];
        private readonly DirectForkJobSlot<Process> _jobs;
        private readonly string? _launchOrigin;
        private JsonObject _snapshot = InitialSnapshot();
        private string? _resultPath;
        private string? _resultHandle;
        private string? _evidenceRoot;
        private Task _initialization = Task.CompletedTask;

        internal DirectForkHttpHelperServer(string? launchOrigin)
        {
            _jobs = new DirectForkJobSlot<Process>(_gate);
            _launchOrigin = IsAllowedOrigin(launchOrigin) ? launchOrigin : null;
        }

        internal async Task RunAsync(CancellationToken token)
        {
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            HelperInstallationManager.CompletePendingUpdate();
            _initialization = Task.Run(() =>
            {
                RefreshRuntime();
                RecoverCompletedResult();
            }, token);
            await RunListenerAsync(HandleAsync, token);
        }

        // The listener owns request admission, event heartbeats and idle
        // shutdown. Installation and runtime initialization stay above it.
        private async Task RunListenerAsync(Func<HttpListenerContext, CancellationToken, Task> dispatch, CancellationToken token)
        {
            using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(token);
            var heartbeats = SendHeartbeatsAsync(shutdown.Token);
            var idle = _lifetime.Idle.WatchAsync(
                () => _lifetime.Busy(!_initialization.IsCompleted, _jobs.IsBusy), shutdown);
            try
            {
                while (!shutdown.IsCancellationRequested)
                {
                    var context = await _listener.GetContextAsync().WaitAsync(shutdown.Token);
                    var requestToken = shutdown.Token;
                    var tracked = context.Request.HttpMethod != "OPTIONS" &&
                        context.Request.Url?.AbsolutePath is not ("/" or "/identity" or "/api/health");
                    if (tracked && !_lifetime.Idle.TryEnter())
                    {
                        context.Response.StatusCode = 503;
                        context.Response.Close();
                        continue;
                    }
                    _ = Task.Run(async () =>
                    {
                        try { await dispatch(context, requestToken); }
                        finally { if (tracked) _lifetime.Idle.Leave(); }
                    });
                }
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
            finally
            {
                shutdown.Cancel();
                await Task.WhenAll(idle, heartbeats);
                CloseEventStreams();
            }
        }

        private void RefreshRuntime()
        {
            if (_jobs.IsBusy) return;
            try
            {
                // File verification can be slow. Never hold the task gate during it.
                var runtime = SodaRuntimeLocator.Load();
                lock (_gate)
                {
                    if (_jobs.IsBusy) return;
                    _snapshot.Remove("stopReason");
                    _snapshot["state"] = _resultPath is null ? "ready" : "completed";
                    _snapshot["permission"] = "checking";
                    _snapshot["distribution"] = new JsonObject { ["state"] = "ready", ["installedVersion"] = runtime.Version, ["targetVersion"] = runtime.Version, ["progressPercent"] = null, ["action"] = "open", ["message"] = "1.0.49 Soda fork、PP-OCRv6 与 R4 已完成文件校验。" };
                    _snapshot["connectedVersions"] = new JsonObject { ["installer"] = ScannerInstallerIdentity.ReadVersion(), ["runtime"] = runtime.Version, ["scanner"] = runtime.CaptureVersion };
                    _snapshot["error"] = null;
                }
            }
            catch (Exception)
            {
                lock (_gate)
                {
                    if (_jobs.IsBusy) return;
                    _snapshot.Remove("stopReason");
                    _snapshot["state"] = "connection_failed";
                    _snapshot["permission"] = "denied";
                    _snapshot["distribution"] = new JsonObject { ["state"] = "repair_required", ["action"] = "repair", ["message"] = "组件文件校验失败；不会回退旧核心。" };
                    _snapshot["connectedVersions"] = new JsonObject { ["installer"] = ScannerInstallerIdentity.ReadVersion() };
                    _snapshot["error"] = new JsonObject { ["userMessage"] = "扫描组件文件缺失或校验失败，请修复安装。", ["recoveryAction"] = "retry", ["diagnosticCode"] = "runtime_repair_required" };
                    RuntimeDiagnosticFailure();
                }
            }
            Publish();
        }

        private void StartDirectFork(string owner, int maxItems = 0, MarkRequest? marks = null)
        {
            var job = _jobs.Reserve();
            _lifetime.Start(owner, marks is not null);
            Process? process = null;
            try
            {
                if (!BeginDiagnosticAttempt(job)) return;
                var runtime = LoadDirectForkRuntime();
                try { _runtimeLeases[job] = SodaRuntimeFileLease.Acquire(runtime); }
                catch { throw new ScannerRuntimeFailureException("扫描组件文件缺失或校验失败，请修复安装。", "runtime_repair_required"); }
                var outputRoot = Path.Combine(SodaRuntimeLocator.DefaultInstallRoot(), "outputs", $"live-{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}-{job}-{Guid.NewGuid():N}");
                Directory.CreateDirectory(outputRoot);
                var start = new ProcessStartInfo { FileName = runtime.EntryPath, WorkingDirectory = runtime.Root, UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                foreach (var argument in DirectForkScanArguments(runtime, outputRoot, maxItems)) start.ArgumentList.Add(argument);
                if (marks is not null)
                {
                    File.WriteAllBytes(Path.Combine(outputRoot, "disc-mark-request.json"), marks.Body);
                    start.ArgumentList.Add("--mark-request-sha256");
                    start.ArgumentList.Add(DiscMarkPlan.Digest(marks.Body));
                }
                if (!_jobs.Publish(job, () =>
                {
                    _markRoot = marks is null ? null : outputRoot;
                    if (marks is null) _snapshot.Remove("discMarks");
                    else _snapshot["discMarks"] = marks.Plan.Receipt("scanning");
                    DirectForkDiagnostics.ApplyRuntime(_snapshot["diagnostics"]!.AsObject(), runtime);
                    _snapshot["diagnostics"]!["stage"] = "permission";
                    _snapshot["state"] = "awaiting_elevation";
                    _snapshot["error"] = null;
                    _snapshot["config"]!["scopeLabel"] = maxItems > 0
                        ? $"增量前 {maxItems} 张 S 级驱动盘 · 仅新增合并"
                        : "完整驱动盘仓库 · 当场读取数量";
                    _snapshot["progress"] = new JsonObject { ["processed"] = 0, ["total"] = maxItems > 0 ? maxItems : null, ["stageLabel"] = "正在等待 Windows 权限确认并切换游戏", ["etaSeconds"] = null };
                    Publish();
                })) return;
                // UAC may block. Cancellation holds this reservation until the
                // prompt returns and any late elevated child actually exits.
                process = Process.Start(start) ?? throw new InvalidOperationException("direct_fork_start_failed");
                if (!_jobs.Attach(job, process))
                {
                    RequestForkTermination(process);
                    _ = Task.Run(() => ReleaseForkAfterExitAsync(process, job));
                    return;
                }
                HelperLog.Write($"DIRECT_FORK_STARTED pid={process.Id} runtime={runtime.Version} maxItems={maxItems}");
                _jobs.Publish(job, () =>
                {
                    _snapshot["state"] = "scanning";
                    _snapshot["permission"] = "granted";
                    _snapshot["diagnostics"]!["stage"] = "preflight";
                    _snapshot["progress"]!["stageLabel"] = maxItems > 0 ? $"正在读取前 {maxItems} 张驱动盘" : "正在读取并识别驱动盘";
                    Publish();
                });
                _ = Task.Run(() => MonitorAsync(process, outputRoot, job, maxItems, marks?.Plan));
            }
            catch (Exception ex)
            {
                PublishJobFailure(job, ex, complete: process is null, launching: process is null);
                if (process is not null)
                {
                    RequestForkTermination(process);
                    _ = Task.Run(() => ReleaseForkAfterExitAsync(process, job));
                }
                throw;
            }
            finally
            {
                // No process was launched (including UAC cancellation). It is
                // now safe to release a stopped pending reservation.
                if (process is null)
                {
                    if (_runtimeLeases.TryRemove(job, out var lease)) lease.Dispose();
                    _jobs.Complete(job, () => { });
                }
            }
        }

        private async Task MonitorAsync(Process process, string outputRoot, long job, int maxItems = 0, DiscMarkPlan? marks = null)
        {
            var terminationRequested = false;
            try
            {
                var clock = Stopwatch.StartNew();
                var watchdog = new DirectForkProgressWatchdog();
                var exited = process.WaitForExitAsync();
                while (!exited.IsCompleted)
                {
                    if (!_jobs.Publish(job, () => { })) return;
                    PublishScanProgressCore(outputRoot, job, maxItems);
                    if (marks is not null) ReadMarkReceipt(job, outputRoot, marks);
                    DirectForkProgressTimeout? timeout = null;
                    if (!exited.IsCompleted && !_jobs.Publish(job, () =>
                    {
                        timeout = watchdog.Observe(_snapshot, clock.ElapsedMilliseconds);
                        if (timeout is null) return;
                        if (_snapshot["diagnostics"] is JsonObject report)
                        {
                            var evidence = report["evidence"]!.AsObject();
                            DirectForkLifecycleDiagnostics.Record(report, "native_progress_unavailable", timeout.Phase);
                            evidence["elapsedMs"] = timeout.ElapsedMs;
                            evidence["timeoutMs"] = timeout.TimeoutMs;
                        }
                    })) return;
                    if (timeout is not null)
                    {
                        // Termination is only a request. Both successful and
                        // rejected requests retain ownership until actual exit.
                        var terminationFailure = RequestForkTermination(process);
                        terminationRequested = true;
                        throw new ScannerRuntimeFailureException(timeout.Code == "scan_start_timeout"
                            ? terminationFailure is not null ? "扫描未能开始，已停止等待。请先关闭画面扫描，再重新连接；也可反馈诊断。" : "扫描未能开始，已停止等待。请等待画面扫描结束后重试；若仍无反应，可反馈诊断。"
                            : terminationFailure is not null ? "扫描长时间没有推进，已停止等待。请先关闭画面扫描，再重新连接；也可反馈诊断。" : "扫描长时间没有推进，已停止等待。请等待画面扫描结束后重试；若再次中断，可反馈诊断。", timeout.Code);
                    }
                    await Task.WhenAny(exited, Task.Delay(500));
                }
                await exited;
                PublishScanProgressCore(outputRoot, job, maxItems);
                if (!_jobs.Publish(job, () => { })) return;
                _jobs.Publish(job, () =>
                {
                    if (_snapshot["diagnostics"] is JsonObject report) report["evidence"]!["exitCode"] = unchecked((uint)process.ExitCode);
                });
                var result = DirectForkTaskOutput.FileFor(outputRoot, "scan-once-result.json");
                var terminalJson = DirectForkLifecycleDiagnostics.ReadTerminal(result, out var terminalFailure);
                if (terminalFailure is not null) _jobs.Publish(job, () =>
                {
                    DirectForkLifecycleDiagnostics.Record(_snapshot["diagnostics"]!.AsObject(), terminalFailure);
                });
                if (marks is not null) ReadMarkReceipt(job, outputRoot, marks);
                if (TryCompleteEscapeStop(job, outputRoot, terminalJson, process.ExitCode, marks is not null)) return;
                if (process.ExitCode != 0)
                {
                    if (terminalJson is not null)
                    {
                        using var failedRun = JsonDocument.Parse(terminalJson);
                        var scannerError = failedRun.RootElement.TryGetProperty("Error", out var errorNode) ? errorNode.GetString() : null;
                        if (scannerError?.Contains("未找到游戏窗口进程", StringComparison.Ordinal) == true)
                            throw new ScannerRuntimeFailureException("请先启动绝区零并保持游戏窗口可用，然后重新扫描。", "game_process_not_found");
                        if (scannerError?.Contains("未发现选中的 S 级驱动盘", StringComparison.Ordinal) == true)
                            throw new ScannerRuntimeFailureException("没有可导入的 S 级驱动盘；本次未生成导入结果。", "direct_fork_terminal_failed");
                    }
                    throw new ScannerRuntimeFailureException("扫描器已退出，结果未进入正式导入。", $"direct_fork_exit_{unchecked((uint)process.ExitCode):X8}");
                }
                if (terminalJson is null) throw new InvalidDataException("direct_fork_result_missing");
                using var run = JsonDocument.Parse(terminalJson);
                if (!DirectForkTaskOutput.MatchesTerminal(outputRoot, run.RootElement)) throw new InvalidDataException("direct_fork_result_identity_mismatch");
                if (DirectForkTaskOutput.IsCancellation(run.RootElement) ||
                    !run.RootElement.GetProperty("Success").GetBoolean() || run.RootElement.GetProperty("Failed").GetInt32() != 0) throw new InvalidDataException("direct_fork_partial");
                if (marks is not null) { ReadMarkReceipt(job, outputRoot, marks, true); return; }
                var staging = DirectForkTaskOutput.FileFor(outputRoot, "scanner-r10c-r4-staging.json");
                if (staging is null) throw new InvalidDataException("direct_fork_result_missing");
                SetCompleted(staging, Path.Combine(Path.GetDirectoryName(staging)!, "r4-evidence"), job);
            }
            catch (Exception ex)
            {
                PublishJobFailure(job, ex, complete: false);
                if (!terminationRequested) RequestForkTermination(process);
            }
            finally { await ReleaseForkAfterExitAsync(process, job); }
        }

        private void ClearScanResult()
        {
            _resultPath = null;
            _resultHandle = null;
            _evidenceRoot = null;
            _snapshot["summary"] = null;
            _snapshot.Remove("stopReason");
        }

        // A canceled sidecar alone is not final. Only an exited ordinary scan
        // may publish this state, and a simultaneous web stop owns its callback.
        private bool TryCompleteEscapeStop(long job, string outputRoot, string? terminalJson, int exitCode, bool marking)
        {
            if (marking || exitCode != 130 || terminalJson is null) return false;
            using var document = JsonDocument.Parse(terminalJson);
            var terminal = document.RootElement;
            if (!DirectForkTaskOutput.IsEscapeStop(terminal) || !DirectForkTaskOutput.MatchesTerminal(outputRoot, terminal))
                return false;
            return _jobs.Complete(job, () =>
            {
                ClearScanResult();
                _snapshot["state"] = "ready";
                _snapshot["stopReason"] = "escape";
                _snapshot["progress"] = null;
                _snapshot["error"] = null;
                if (_snapshot["diagnostics"] is JsonObject report)
                {
                    if (report["counts"] is JsonObject counts)
                    {
                        counts["processed"] = terminal.GetProperty("Completed").GetInt32();
                        counts["failed"] = terminal.GetProperty("Failed").GetInt32();
                        foreach (var (field, key) in new[] { ("Visited", "visited"), ("Queued", "queued") })
                            if (terminal.TryGetProperty(field, out var value) && value.TryGetBoundedInteger(100000, out var n)) counts[key] = (int)n;
                    }
                    DirectForkDiagnostics.Finish(report, "cancelled", "none", DiagnosticElapsedMilliseconds());
                }
                Publish();
            });
        }

        private void PublishScanProgress(string outputRoot, long job) =>
            PublishScanProgressCore(outputRoot, job, 0);

        private void PublishScanProgressCore(string outputRoot, long job, int maxItems)
        {
            try
            {
                var log = DirectForkTaskOutput.FileFor(outputRoot, "scan.log");
                var terminal = DirectForkTaskOutput.FileFor(outputRoot, "scan-once-result.json");
                int? total;
                lock (_gate) total = _snapshot["progress"]?["total"]?.GetValue<int>();
                // A partial/invalid sidecar must not hide readable log counters.
                // Classify a bad sidecar only after actual exit; writing is transient.
                var terminalJson = DirectForkLifecycleDiagnostics.ReadTerminal(terminal, out _);
                var update = DirectForkProgress.Read(log is null ? "" : DirectForkProgress.ReadLogFile(log), terminalJson, total, maxItems);
                if (update is null) return;
                _jobs.Publish(job, () =>
                {
                    _snapshot["state"] = update["state"]!.DeepClone();
                    _snapshot["permission"] = "granted";
                    _snapshot["progress"] = update["progress"]!.DeepClone();
                    _snapshot["error"] = update["error"]?.DeepClone();
                    if (_snapshot["diagnostics"] is JsonObject report && update["diagnostics"] is JsonObject facts) DirectForkDiagnostics.Merge(report, facts);
                    Publish();
                });
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                // The fork can still be writing its current log or terminal sidecar.
            }
        }

        private void StopDirectFork()
        {
            var running = _jobs.Stop(() =>
            {
                if (_markRoot is { } root && _jobs.IsBusy)
                {
                    if (_snapshot["discMarks"] is JsonObject receipt) receipt["phase"] = "stopped";
                    try { File.WriteAllText(Path.Combine(root, "disc-mark-stop"), "stop"); }
                    catch (IOException) { /* The process termination below remains in effect. */ }
                    _markRoot = null;
                }
                if (_snapshot["state"]?.GetValue<string>() is "checking" or "awaiting_elevation" or "scanning" && _snapshot["diagnostics"] is JsonObject report)
                    DirectForkDiagnostics.Finish(report, "cancelled", "none", DiagnosticElapsedMilliseconds());
                ClearScanResult();
                _snapshot["state"] = _jobs.IsBusy ? "scanning" : "ready";
                if (_jobs.IsBusy)
                {
                    _snapshot["progress"] ??= new JsonObject { ["processed"] = 0, ["total"] = null };
                    _snapshot["progress"]!["stageLabel"] = "正在结束画面扫描，请稍候；若 Windows 权限提示仍在，请取消。";
                    _snapshot["progress"]!["etaSeconds"] = null;
                }
                else _snapshot["progress"] = null;
                _snapshot["error"] = null;
                Publish();
            }, () =>
            {
                _snapshot["state"] = "ready";
                _snapshot["progress"] = null;
                Publish();
            });
            if (running is not null) RequestForkTermination(running);
        }


        private string SummaryString(string name) => _snapshot["summary"]![name]!.GetValue<string>();
        private JsonObject Snapshot() { lock (_gate) return _snapshot.DeepClone().AsObject(); }

        private void CloseEventStreams()
        {
            HttpListenerResponse[] clients;
            lock (_gate)
            {
                clients = [.. _eventClients.Keys];
                _eventClients.Clear();
                _eventWriteGates.Clear();
            }
            foreach (var response in clients) try { response.Close(); } catch { }
        }

        public void Dispose()
        {
            // Closing a completed host must not publish a synthetic "ready"
            // snapshot that erases a result already delivered to the browser.
            if (_jobs.IsBusy) try { StopDirectFork(); } catch { }
            CloseEventStreams();
            if (_listener.IsListening) _listener.Stop(); _listener.Close();
        }
    }

    internal static async Task WriteDirectForkEventAsync(Stream stream, SemaphoreSlim gate, JsonNode value, CancellationToken token)
        => await WriteDirectForkFrameAsync(stream, gate, $"data: {value.ToJsonString()}\n\n", token);

    internal static async Task WriteDirectForkFrameAsync(Stream stream, SemaphoreSlim gate, string frame, CancellationToken token)
    {
        var bytes = Encoding.UTF8.GetBytes(frame);
        await gate.WaitAsync(token);
        try { await stream.WriteAsync(bytes, token); await stream.FlushAsync(token); }
        finally { gate.Release(); }
    }

    internal static JsonObject RecoverDirectForkResultForTests(string root)
    {
        using var server = new DirectForkHttpHelperServer(null);
        return server.RecoverCompletedResultForTests(root);
    }

    internal const int MinIncrementalPrefixItems = 10;
    internal const int MaxIncrementalPrefixItems = 300;

    internal static bool TryParseStartScanRequest(string? body, out int maxItems, out string? error)
    {
        maxItems = 0;
        error = null;
        if (string.IsNullOrWhiteSpace(body)) return true;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "invalid_scan_request";
                return false;
            }
            var scanMode = document.RootElement.TryGetProperty("scanMode", out var modeNode) && modeNode.ValueKind == JsonValueKind.String
                ? modeNode.GetString()
                : "full";
            if (string.Equals(scanMode, "full", StringComparison.Ordinal))
            {
                if (document.RootElement.TryGetProperty("maxItems", out var fullMaxNode) &&
                    fullMaxNode.ValueKind != JsonValueKind.Null &&
                    (!fullMaxNode.TryGetInt32(out var fullMax) || fullMax != 0))
                {
                    error = "invalid_scan_request";
                    return false;
                }
                maxItems = 0;
                return true;
            }
            if (string.Equals(scanMode, "incremental_prefix", StringComparison.Ordinal))
            {
                if (!document.RootElement.TryGetProperty("maxItems", out var maxNode) ||
                    !maxNode.TryGetInt32(out var requested) ||
                    requested < MinIncrementalPrefixItems ||
                    requested > MaxIncrementalPrefixItems)
                {
                    error = "invalid_scan_request";
                    return false;
                }
                maxItems = requested;
                return true;
            }
            error = "invalid_scan_request";
            return false;
        }
        catch (JsonException)
        {
            error = "invalid_scan_request";
            return false;
        }
    }

    internal static string[] DirectForkScanArguments(SodaRuntimeIdentity runtime, string outputRoot) =>
        DirectForkScanArguments(runtime, outputRoot, 0);

    internal static string[] DirectForkScanArguments(SodaRuntimeIdentity runtime, string outputRoot, int maxItems) =>
        ["--scan-once", "--output-root", outputRoot, "--scan-directory", DirectForkTaskOutput.DirectoryFor(outputRoot), "--max-items", Math.Max(0, maxItems).ToString(System.Globalization.CultureInfo.InvariantCulture), "--rarities", "S", "--include-non15",
         "--capture-mode", "gdi", "--ocr-engine", "ppocrv6", "--ppocrv6-worker", runtime.PpOcrV6.WorkerPath,
         "--ppocrv6-model", runtime.PpOcrV6.ModelPath, "--ppocrv6-config", runtime.PpOcrV6.ConfigPath];

}
