using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using ZZZScannerNext.Cleaning;
using ZZZScannerNext.Core;
using ZZZScannerNext.Ocr;

namespace ZZZScannerNext.Scanning;

public sealed partial class ScanController
{
    public async Task<ScanSessionResult> ScanAsync(
        ScanOptions options,
        IProgress<ScanProgress> progress,
        CancellationToken cancellationToken)
    {
        var (profile, requestedFastMode, fastModeActive, fastModeMessage) = ResolveScanProfile(options);

        var outputDir = AppPaths.CreateScanDirectory();
        using var scanLog = new ScanLog(Path.Combine(outputDir, "scan.log"));
        var results = new ConcurrentBag<DriveDiscExport>();
        var r4Records = new ConcurrentDictionary<int, R4ScanRecord>();
        int? observedTotal = null;
        TraversalPositionGuard? markPosition = null;
        string viewport = "unknown";
        var ocrWorkerCount = options.MarkPlan is null ? ResolveOcrWorkerCount(options) : 1;
        var ocrIntraOpThreads = ResolveOcrIntraOpThreads(options, ocrWorkerCount);
        var queueCapacity = ResolveOcrQueueCapacity(options, ocrWorkerCount);
        var queue = new BlockingCollection<DiscCapture>(boundedCapacity: queueCapacity);
        var ocrResults = new BlockingCollection<OcrWorkResult>(boundedCapacity: queueCapacity);
        var counters = new Counters();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var traversalMode = ResolveTraversalMode(options, profile);
        var rowAdvanceMode = ResolveRowAdvanceMode(options, profile);
        options.RowAdvanceMode = rowAdvanceMode;
        if (rowAdvanceMode == RowAdvanceMode.NativeEdgeClick
            && traversalMode != ScanTraversalMode.OverlapSignaturePage)
        {
            throw new ArgumentException("NativeEdgeClick row advance requires OverlapSignaturePage traversal.");
        }
        var adaptiveTimingActive = options.AdaptiveTiming ?? requestedFastMode;
        var panelStability = new PanelStabilitySelector(options.PanelStabilityMode);
        var runtimeState = new ScanRuntimeState(
            QuickPanelAcceptEnabled: false,
            adaptiveTimingActive,
            adaptiveTimingActive ? new AdaptiveTimingState() : null,
            AdaptiveOcrThrottle.ForWorkers(queueCapacity, ocrWorkerCount, options.OcrBatchSize),
            panelStability,
            new PanelProbeHealth(),
            new ProfileHealthGate(),
            options.PanelAcceptMode,
            options.PostScrollPanelAcceptMode,
            options.PanelFloorMode,
            Math.Clamp(options.PanelMinAcceptFloorMs, 90, 120),
            Math.Clamp(options.SameRowPanelMinAcceptFloorMs, 100, 120),
            Math.Clamp(options.PostScrollPanelMinAcceptFloorMs, 100, 120),
            EffectiveScrollTickDelay(profile, options.ScrollTickDelayOverrideMs));

        scanLog.Write($"AppVersion={AppInfo.Version}, AssemblyVersion={AppInfo.AssemblyVersion}, FileVersion={AppInfo.FileVersion}, ExecutablePath={AppInfo.ExecutablePath}, ExecutableLastWriteTime={AppInfo.ExecutableLastWriteTime?.ToString("O") ?? "unknown"}, RuntimeDirectory={AppInfo.BaseDirectory}");
        scanLog.Write($"Start scan. Profile={profile.Name}, Traversal={traversalMode}, RowAdvanceMode={rowAdvanceMode}, Process={options.ProcessName}, MaxItems={options.MaxItems}, Rarities={string.Join(",", options.Rarities)}, BringToFront={options.BringToFront}, StopAtNonLevel15={options.StopAtNonLevel15}, HighSpeedOcr={options.HighSpeedOcr}, OcrShadowDataset={options.OcrShadowDataset}, FastOcrShadow={options.FastOcrShadow}, FastOcrAssist={options.FastOcrAssist}, FastModeRequested={requestedFastMode}, FastModeActive={fastModeActive}, AdaptiveTimingRequested={options.AdaptiveTiming?.ToString() ?? "auto"}, AdaptiveTimingActive={adaptiveTimingActive}, PanelStabilityMode={options.PanelStabilityMode}, ScrollAcceptMode={options.ScrollAcceptMode}, PanelAcceptMode={options.PanelAcceptMode}, PostScrollPanelAcceptMode={options.PostScrollPanelAcceptMode}, PanelFloorMode={options.PanelFloorMode}, PanelMinAcceptFloorMs={Math.Clamp(options.PanelMinAcceptFloorMs, 90, 120)}, SameRowPanelMinAcceptFloorMs={Math.Clamp(options.SameRowPanelMinAcceptFloorMs, 100, 120)}, PostScrollPanelMinAcceptFloorMs={Math.Clamp(options.PostScrollPanelMinAcceptFloorMs, 100, 120)}, ScrollTickDelayOverrideMs={(options.ScrollTickDelayOverrideMs <= 0 ? 0 : Math.Clamp(options.ScrollTickDelayOverrideMs, 50, 80))}, EffectiveScrollTickDelayMs={runtimeState.EffectiveScrollTickDelayMs}, OverlapConflictMode={options.OverlapConflictMode}, CaptureModeRequested={options.CaptureMode}, CollectVisualProfile={options.CollectVisualProfile}, VisualProfileId={options.VisualProfileId}, VisualProfileClient={options.VisualProfileClient}, VisualQualityLabel={options.VisualQualityLabel}, ProfileRouting={options.ProfileRouting}, OcrWorkers={ocrWorkerCount}, OcrBatchSize={options.OcrBatchSize}, OcrQueueCapacity={queueCapacity}, OcrIntraOpThreads={ocrIntraOpThreads}");
        if (options.CollectVisualProfile)
        {
            scanLog.Write($"VISUAL_PROFILE_COLLECTION_PROTOCOL client={options.VisualProfileClient}, requestedProfile={options.VisualProfileId}, quality={options.VisualQualityLabel}, capture={options.CaptureMode}, fastOcrAssist={options.FastOcrAssist}, panelAccept={options.PanelAcceptMode}, scrollAccept={options.ScrollAcceptMode}, maxItems={options.MaxItems}");
        }
        if (options.PanelStabilityMode == PanelStabilityMode.Auto)
        {
            scanLog.Write($"Panel stability auto enabled. WarmupItems={PanelStabilitySelector.DefaultWarmupItems}, TextCoreGainMs={PanelStabilitySelector.MinimumTextCoreGainMilliseconds}.");
        }
        if (adaptiveTimingActive)
        {
            scanLog.Write($"Adaptive timing enabled for this scan only. WarmupItems={AdaptiveTimingState.DefaultWarmupItems}.");
        }
        var ocrPacing = runtimeState.OcrThrottle!.Observe(0);
        scanLog.Write($"OCR pacing active independently of fast/adaptive panel modes. HighBacklog={ocrPacing.HighBacklogThreshold}, LowBacklog={ocrPacing.LowBacklogThreshold}, MaximumAddedDelayMs=300, BasePanelTimingUnchanged=True.");
        if (requestedFastMode)
        {
            scanLog.Write($"Fast mode {(fastModeActive ? "enabled" : "disabled")}. {fastModeMessage}");
        }
        using var ocrDiagnostics = new OcrDiagnosticsWriter(Path.Combine(outputDir, "ocr_diagnostics.csv"));
        using var ocrShadowDataset = options.OcrShadowDataset
            ? new OcrShadowDatasetWriter(outputDir, profile.OrderedRoiKeys())
            : null;
        if (ocrShadowDataset is not null)
        {
            scanLog.Write($"OCR shadow dataset enabled. Csv={Path.Combine(outputDir, "ocr_shadow.csv")}");
        }
        using var fastOcrShadow = options.FastOcrShadow
            ? FastOcrShadowRecorder.TryCreate(outputDir, options.FastOcrTemplateIndexFile, profile.OrderedRoiKeys(), scanLog.Write)
            : null;
        if (fastOcrShadow is not null)
        {
            scanLog.Write($"Fast OCR shadow enabled. Index={fastOcrShadow.IndexFile}, Templates={fastOcrShadow.TemplateCount}, Csv={Path.Combine(outputDir, "ocr_fast_shadow.csv")}");
        }
        FastOcrAssistEngine? fastOcrAssist = null;
        FastOcrAssistRecorder? fastOcrAssistRecorder = null;
        ResourceMonitor? resourceMonitor = null;
        Exception? pendingException = null;
        Exception? ocrException = null;
        ScanSessionDiagnostics? sessionDiagnostics = null;
        ScanWindowObservation? observedWindow = null;
        var drainingQueuedOcrAfterFailure = false;
        ForegroundScanStop? escape = null;

        try
        {
            Report(progress, counters, $"加载窗口：{options.ProcessName}");
            using var window = GameWindow.Find(options.ProcessName);
            resourceMonitor = ResourceMonitor.Start(Path.Combine(outputDir, "resource.csv"), window.ProcessName,
                () => new ResourceCounterSnapshot(Volatile.Read(ref counters.Visited), Volatile.Read(ref counters.Queued),
                    Volatile.Read(ref counters.Completed), Volatile.Read(ref counters.Failed)), scanLog.Write);
            var ppOcrGeometry = options.OcrEngine == OcrEngine.PpOcrV6
                ? PpOcrV6CaptureGeometryContract.Load()
                : null;
            if (options.BringToFront)
            {
                window.BringToFront();
            }

            // Record the restored client before geometry validation: a rejected
            // layout also needs to identify the surface that failed.
            observedWindow = ScanWindowObservation.From(window);
            scanLog.Write(observedWindow.ProgressLine);
            // Inactive fullscreen clients can temporarily report 0x0. Validate
            // the restored content size before preflight can send game input.
            ppOcrGeometry?.EnsureCompatible(profile, window.ClientScreenRect.Size, window.IsCloud);
            if (options.MarkPlan is not null && (!DiscMarkGeometry.Supports(window.ClientScreenRect.Size, window.IsCloud)
                || profile.VisibleColumns != 9 || profile.VisibleRows != 4))
                throw new InvalidDataException("mark_geometry_unsupported");
            window.BindCaptureContext();
            await using var watch = ForegroundScanStop.Start(options.MarkPlan is not null,
                window.IsTargetForeground, static () => GetAsyncKeyState(0x1B), linked);
            escape = watch;
            if (watch is not null)
            {
                window.ConfigureScanStopGuard(watch.CheckBeforeInput);
                watch.CheckBeforeInput();
            }
            window.ConfigureCaptureMode(options.CaptureMode, scanLog.Write);

            Report(progress, counters, $"窗口客户区：{window.ClientScreenRect.Width} x {window.ClientScreenRect.Height}，DPI：{window.Dpi}，坐标倍率：{window.CoordinateScale:F2}");
            scanLog.Write($"Window client={window.ClientScreenRect}, dpi={window.Dpi}, scale={window.CoordinateScale:F2}, captureModeActive={window.ActiveCaptureMode}");
            viewport = $"{window.ClientScreenRect.Width}x{window.ClientScreenRect.Height}";
            var visualProfile = RuntimeVisualProfile.Create(
                options.ProcessName,
                options.VisualProfileId,
                options.VisualQualityLabel,
                options.VisualProfileClient,
                options.CaptureMode,
                window);
            visualProfile.ProfileRoutingDecision = options.ProfileRouting.ToString().ToLowerInvariant();
            runtimeState.VisualProfileId = visualProfile.ProfileId;
            visualProfile.Save(outputDir);
            scanLog.Write($"VISUAL_PROFILE_SELECTED id={visualProfile.ProfileId}, trainingProfile={visualProfile.TrainingProfileId}, profileFamily={visualProfile.ProfileFamilyId}, geometryStatus={visualProfile.ProfileGeometryStatus}, requested_label={visualProfile.RequestedProfileId}, detected_profile={visualProfile.DetectedProfileId}, detected_geometry={visualProfile.GeometryKey}, clientKind={visualProfile.ClientKind}, quality={visualProfile.QualityLabel}, size={visualProfile.ClientWidth}x{visualProfile.ClientHeight}, dpi={visualProfile.Dpi}, captureRequested={visualProfile.CaptureModeRequested}, captureActive={visualProfile.CaptureModeActive}, frameBackend={visualProfile.CaptureFrameBackend}, profileRouting={options.ProfileRouting}");
            if (!visualProfile.ProfileId.Equals(visualProfile.DetectedProfileId, StringComparison.OrdinalIgnoreCase))
            {
                scanLog.Write($"VISUAL_PROFILE_LABEL_GEOMETRY_MISMATCH requested_label={visualProfile.ProfileId}, detected_profile={visualProfile.DetectedProfileId}, detected_geometry={visualProfile.GeometryKey}");
            }

            using var inventoryRecognizer = CreateOcrRecognizer(options, outputDir, "inventory", ocrIntraOpThreads, linked.Token);
            Task[] ocrWorkers = [];
            var resultConsumer = Task.CompletedTask;
            var captureCompleted = false;

            try
            {
                var preflight = await PrepareBackpackAsync(
                    window,
                    profile,
                    inventoryRecognizer,
                    visualProfile.ProfileId,
                    progress,
                    counters,
                    scanLog,
                    linked.Token);
                var transformClass = VisualProbeEvaluator.TransformClassName(preflight.Anchor.TransformClass);
                sessionDiagnostics = new ScanSessionDiagnostics
                {
                    ClientKind = window.IsCloud ? "cloud" : "local",
                    ClientWidth = visualProfile.ClientWidth,
                    ClientHeight = visualProfile.ClientHeight,
                    Dpi = visualProfile.Dpi,
                    CaptureMode = visualProfile.CaptureModeActive,
                    VisualProfileId = visualProfile.ProfileId,
                    PreflightState = "accepted",
                    VisualTransformClass = transformClass,
                    AnchorScore = preflight.Anchor.Score,
                    GridScore = preflight.GridStructureScore,
                    WarehouseHeaderDetected = preflight.HeaderDetected,
                    HeaderScore = preflight.HeaderScore,
                    GridStructureScore = preflight.GridStructureScore,
                    LayoutScore = preflight.LayoutScore,
                    InventoryCountDetected = preflight.InventoryCount.HasValue,
                    CountConsensusFrames = preflight.CountConsensusFrames,
                    HueDelta = preflight.Anchor.HueDelta,
                    SaturationDeltaPct = preflight.Anchor.SaturationDeltaPercent,
                    ValueDeltaPct = preflight.Anchor.ValueDeltaPercent
                };

                var shiftedVisualEnvironment = preflight.Anchor.TransformClass != VisualTransformClass.Neutral;
                observedTotal = preflight.InventoryCount;
                if (options.MarkPlan is { } requested && CheckMarkInventory(requested, observedTotal, outputDir) is { } receipt)
                {
                    return new ScanSessionResult { OutputDirectory = outputDir, ExportFile = receipt, Diagnostics = sessionDiagnostics };
                }
                if (options.FastOcrAssist && !ScanModeDefaults.AllowsTemplateAssist(window.IsCloud, shiftedVisualEnvironment))
                {
                    options.FastOcrAssist = false;
                    scanLog.Write($"Fast OCR assist disabled. cloud={window.IsCloud}, visualTransformClass={transformClass}; PP-OCR remains authoritative.");
                }

                if (options.FastOcrAssist)
                {
                    var requiredFastOcrLabels = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["mainStat"] = _wikiData.StatRules.SlotMainStats.Values
                            .SelectMany(stats => stats)
                            .Where(stat => !string.IsNullOrWhiteSpace(stat))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .OrderBy(stat => stat, StringComparer.OrdinalIgnoreCase)
                            .ToArray()
                    };
                    fastOcrAssist = FastOcrAssistEngine.TryCreate(
                        options.FastOcrTemplateIndexFile,
                        profile.OrderedRoiKeys(),
                        visualProfile.ProfileId,
                        options.ProfileRouting,
                        requiredFastOcrLabels,
                        scanLog.Write);
                    fastOcrAssistRecorder = fastOcrAssist?.CreateRecorder(outputDir);
                    if (fastOcrAssist is not null)
                    {
                        scanLog.Write($"Fast OCR assist enabled. Index={fastOcrAssist.IndexFile}, Templates={fastOcrAssist.TemplateCount}, VisualProfile={fastOcrAssist.VisualProfileId}, ProfileRouting={fastOcrAssist.ProfileRoutingMode}, Csv={Path.Combine(outputDir, "ocr_fast_assist.csv")}");
                    }
                }

                var warehousePolicy = (profile.VisualProbes ?? new VisualProbeOptions()).WarehousePreflight ?? new WarehousePreflightPolicy();
                var contextGuard = new WarehouseContextGuard(
                    window,
                    preflight.MonitorPlan,
                    warehousePolicy,
                    inventoryRecognizer,
                    scanLog);
                if (options.MarkPlan is null) window.ConfigureInputGuard(contextGuard.EnsureHealthy);
                else
                {
                    var stopFile = Path.GetFullPath(Path.Combine(outputDir, "..", "disc-mark-stop"));
                    window.ConfigureInputGuard(() =>
                    {
                        if (File.Exists(stopFile) || (GetAsyncKeyState(0x1B) & 0x8000) != 0)
                            throw new OperationCanceledException("mark_interrupted");
                        contextGuard.EnsureHealthy();
                    });
                }
                window.LeftClick(window.ToScreenPoint(profile.Point("driveDiscTab")));
                await Task.Delay(profile.ClickDelayMs, linked.Token);
                await ResetListToTopAsync(window, profile, progress, counters, scanLog, preflight.InventoryCount, linked.Token);
                Report(progress, counters, "已定位到驱动盘列表顶部。");

                // PP-OCRv6 always permits guarded per-field retries. Legacy engines require a shifted environment.
                var normalizedRetryEnabled = shiftedVisualEnvironment || options.OcrEngine == OcrEngine.PpOcrV6;
                // Marking lends the warm preflight recognizer to a single worker after selecting the origin.
                Task[] StartWorkers(IOcrRecognizer? borrowed = null) =>
                    StartOcrWorkers(queue, ocrResults, outputDir, options, scanLog, ocrWorkerCount, ocrIntraOpThreads,
                        counters, ocrDiagnostics, ocrShadowDataset, fastOcrShadow, fastOcrAssist, fastOcrAssistRecorder,
                        normalizedRetryEnabled, window.IsCloud, linked, borrowed);
                if (options.MarkPlan is null) ocrWorkers = StartWorkers();
                resultConsumer = StartGuardedOcrTask(() => ConsumeOcrResults(ocrResults, results, r4Records, counters, outputDir, progress, scanLog, options, linked), linked);
                if (options.MarkPlan is { } markPlan)
                {
                    // Reuse the ordinary first-cell selection witness, but queue only the origin.
                    // No warehouse producer or import manifest runs on this path.
                    var panel = window.ToScreenRectangle(profile.Rectangle("detailPanel"));
                    var grid = ProfileRectangleOrFallback(window, profile, "listGridRect", BuildListGridFallback(window, profile, 4, 9));
                    await WaitForListStableAsync(window, profile, grid, scanLog, linked.Token);
                    markPosition = new TraversalPositionGuard(window, profile, scanLog, markPlan.WarehouseCount > 36, linked.Token);
                    markPosition.BindVerifiedPosition(1);
                    options.MaxItems = 1;
                    await ScanVisualRowAsync(window, profile, queue, options, runtimeState, counters, progress, scanLog,
                        profile.Point("driveDiscOffset"), profile.Point("driveDiscStep"), panel, BuildRois(window, profile, panel),
                        window.ToScreenPoint(profile.Point("statBackgroundOffset"), clientToScreen: false), profile.Color("statRowBackground"),
                        pass: 1, row: 1, isBottom: false, maxColumns: Math.Min(2, markPlan.WarehouseCount), logicalRow: 1,
                        treatBlankAsEnd: false, panelChangeProbeRect: ProfileRectangleOrFallback(window, profile, "panelChangeProbeRect", panel),
                        token: linked.Token, enforceSafeBand: true);
                    ocrWorkers = StartWorkers(inventoryRecognizer);
                }
                else
                    await ProduceCapturesAsync(window, profile, queue, options, runtimeState, counters, progress, scanLog, preflight.InventoryCount, traversalMode, linked.Token);
                captureCompleted = true;
                Report(progress, counters, "截图采集完成，后台 OCR 正在收尾。");
            }
            catch (OperationCanceledException)
            {
                scanLog.Write("Scan canceled.");
                Report(progress, counters, "扫描已停止。");
            }
            catch (Exception ex)
            {
                pendingException = ex;
                if (ex is IScannerFailureException scannerFailure)
                {
                    Interlocked.CompareExchange(ref counters.StopReason, scannerFailure.Code, null);
                }
                scanLog.Write("Scan failed:");
                scanLog.Write(ex.ToString());
                Report(progress, counters, $"扫描失败：{ex.Message}");
            }
            finally
            {
                queue.CompleteAdding();
                var earlyStopDisposition = ScanEarlyStopPolicy.Resolve(
                    captureCompleted,
                    pendingException is not null,
                    cancellationToken.IsCancellationRequested || escape?.Requested == true,
                    !string.IsNullOrWhiteSpace(Volatile.Read(ref counters.StopReason)));
                if (earlyStopDisposition == ScanEarlyStopDisposition.DrainQueuedOcr)
                {
                    drainingQueuedOcrAfterFailure = true;
                    var backlog = Math.Max(0, Volatile.Read(ref counters.Queued) - Volatile.Read(ref counters.Completed) - Volatile.Read(ref counters.Failed));
                    scanLog.WriteEvent(
                        "OCR_DRAIN_START",
                        $"reason=capture_failure, queued={counters.Queued}, completed={counters.Completed}, failed={counters.Failed}, backlog={backlog}");
                }
                else if (earlyStopDisposition == ScanEarlyStopDisposition.DiscardQueuedOcr)
                {
                    Interlocked.CompareExchange(ref counters.StopAfterIndex, Math.Max(1, Volatile.Read(ref counters.Queued)), 0);
                    var discarded = DisposeQueuedCaptures(queue);
                    if (discarded > 0)
                    {
                        scanLog.Write($"Discarded {discarded} queued captures after early stop.");
                    }

                    linked.Cancel();
                }
            }

            try
            {
                await Task.WhenAll(ocrWorkers);
            }
            catch (Exception ex)
            {
                ocrException = ex;
                scanLog.Write("OCR worker failed:");
                scanLog.Write(ex.ToString());
            }
            finally
            {
                ocrResults.CompleteAdding();
            }

            await resultConsumer;
            if (options.MarkPlan is { } plan)
            {
                if (!captureCompleted || pendingException is not null || ocrException is not null ||
                    linked.IsCancellationRequested || !string.IsNullOrEmpty(counters.StopReason) || markPosition is null ||
                    counters.Visited != 1 || counters.Queued != 1 || counters.Completed != 1 ||
                    counters.Failed != 0 || r4Records.Count != 1)
                    throw new InvalidDataException("mark_origin_unavailable");

                await SupplementGameMarksAsync(plan, window, profile, options, markPosition, scanLog,
                    outputDir, observedTotal!.Value, r4Records.Values.Single(), inventoryRecognizer, linked.Token);
                return new ScanSessionResult
                {
                    OutputDirectory = outputDir, ExportFile = Path.Combine(outputDir, "disc-mark-result.json"),
                    Visited = counters.Visited, Queued = counters.Queued, Completed = counters.Completed,
                    Diagnostics = sessionDiagnostics
                };
            }
            if (drainingQueuedOcrAfterFailure)
            {
                var remaining = Math.Max(0, Volatile.Read(ref counters.Queued) - Volatile.Read(ref counters.Completed) - Volatile.Read(ref counters.Failed));
                scanLog.WriteEvent(
                    "OCR_DRAIN_DONE",
                    $"queued={counters.Queued}, completed={counters.Completed}, failed={counters.Failed}, remaining={remaining}, discarded=0");
            }

            linked.Cancel();
        }
        catch (OperationCanceledException) when (escape?.Requested == true)
        {
            scanLog.Write("Scan canceled.");
            Report(progress, counters, "扫描已停止。");
        }
        catch (Exception ex)
        {
            pendingException ??= ex;
            scanLog.Write("Scan session failed before terminal export:");
            scanLog.Write(ex.ToString());
        }
        finally
        {
            markPosition?.Dispose();
            fastOcrAssistRecorder?.Dispose();
            if (resourceMonitor is not null) await resourceMonitor.StopAsync();
        }

        if (options.MarkPlan is not null)
            throw pendingException ?? ocrException ?? new InvalidDataException("mark_interrupted");
        // A stop can race a context failure (Esc also reaches the game), or
        // arrive after the last capture while OCR is draining. Never stage it.
        if (escape?.Requested == true)
        {
            DisposeQueuedCaptures(queue);
            scanLog.WriteEvent("SCAN_TERMINAL",
                $"visited={counters.Visited}, queued={counters.Queued}, completed={counters.Completed}, failed={counters.Failed}, partial=True, terminationCode=scan_escape, exportFile=");
            throw new ForegroundScanStoppedException(outputDir, counters.Visited, counters.Queued, counters.Completed, counters.Failed);
        }
        var ordered = results.OrderBy(x => x.Index).ToList();
        var terminationCode = Volatile.Read(ref counters.StopReason) ?? "";
        var partial = pendingException is not null
            || ocrException is not null
            || cancellationToken.IsCancellationRequested
            || counters.Failed > 0
            || !string.IsNullOrWhiteSpace(terminationCode);
        string? traversalError = partial ? "scan_partial" : options.MaxItems > 0 ? "bounded_scan" : null;
        if (options.OcrEngine == OcrEngine.PpOcrV6 && options.MaxItems == 0 && !partial)
        {
            try
            {
                var selected = counters.Traversal.Validate(observedTotal ?? -1, profile.VisibleColumns,
                    options.Rarities, counters.Visited, counters.Queued, counters.Completed,
                    counters.Failed, r4Records.Count, partial);
                ScanTraversalEvidence.EnsureImportable(selected);
                if (r4Records.Values.Any(record => record.Export is not null && !options.Rarities.Contains(record.Export.Rarity)))
                    throw new InvalidDataException("r4_selected_rarity_mismatch");
            }
            catch (Exception exception) when (exception is InvalidDataException or ScannerFailureException)
            {
                traversalError = exception is ScannerFailureException failure ? failure.Code : exception.Message;
                terminationCode = traversalError;
                partial = true;
                pendingException = exception;
            }
        }
        else if (options.OcrEngine == OcrEngine.PpOcrV6 && options.MaxItems > 0 && !partial)
        {
            try
            {
                if (counters.Queued <= 0)
                    throw new ScannerFailureException(
                        "scan_no_importable_s_discs",
                        "未发现选中的 S 级驱动盘",
                        "增量前 N 张扫描范围内未检测到可导入的 S 级驱动盘。",
                        "请确认驱动仓库已按获取时间排序并包含 S 级驱动盘后重试。");
                if (r4Records.Count != counters.Queued)
                    throw new InvalidDataException("r4_sequence_or_total_mismatch");
                if (r4Records.Values.Any(record => record.Export is not null && !options.Rarities.Contains(record.Export.Rarity)))
                    throw new InvalidDataException("r4_selected_rarity_mismatch");
            }
            catch (Exception exception) when (exception is InvalidDataException or ScannerFailureException)
            {
                traversalError = exception is ScannerFailureException failure ? failure.Code : exception.Message;
                terminationCode = traversalError;
                partial = true;
                pendingException = exception;
            }
        }
        if (options.OcrEngine == OcrEngine.PpOcrV6)
            await counters.Traversal.WriteAsync(outputDir, observedTotal, profile.VisibleColumns,
                options.Rarities, counters.Visited, counters.Queued, counters.Completed,
                counters.Failed, r4Records.Count, partial, traversalError);
        var exportFile = Path.Combine(outputDir, partial ? "export.partial.json" : "export.json");
        await File.WriteAllTextAsync(exportFile, JsonSerializer.Serialize(ordered, JsonDefaults.Write), CancellationToken.None);
        if (options.OcrEngine == OcrEngine.PpOcrV6 && !partial)
        {
            if (!observedTotal.HasValue || observedTotal.Value <= 0)
                throw new InvalidDataException("r4_expected_total_missing");
            var r4ExpectedTotal = counters.Queued;
            var r4File = await R4StagingWriter.WriteAsync(
                outputDir, r4ExpectedTotal, viewport,
                r4Records.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToArray(),
                options.MaxItems,
                options.MaxItems == 0 && options.Rarities.Count == 1 && options.Rarities.Contains("S")
                    ? counters.Traversal.MarkLayout(r4ExpectedTotal) : null);
            scanLog.WriteEvent("R4_MANIFEST_READY", $"expectedTotal={r4ExpectedTotal}, warehouseTotal={observedTotal.Value}, maxItems={options.MaxItems}, records={r4Records.Count}, file={Path.GetFileName(r4File)}");
        }
        scanLog.WriteEvent(
            "SCAN_TERMINAL",
            $"visited={counters.Visited}, queued={counters.Queued}, completed={counters.Completed}, failed={counters.Failed}, partial={partial}, terminationCode={terminationCode}, exportFile={Path.GetFileName(exportFile)}");
        var terminalSnapshot = new ScanTerminalSnapshot(
            outputDir,
            exportFile,
            ordered.Count,
            counters.Visited,
            counters.Queued,
            counters.Completed,
            counters.Failed,
            partial,
            terminationCode);

        if (pendingException is not null)
        {
            pendingException = new ScanSessionDiagnosticException(pendingException, sessionDiagnostics, terminalSnapshot, observedWindow);

            ExceptionDispatchInfo.Capture(pendingException).Throw();
        }

        if (ocrException is not null)
        {
            throw new ScanSessionDiagnosticException(new ScannerFailureException(
                "ocr_worker_failed",
                "OCR 识别进程失败",
                "后台 OCR 工作线程发生异常。",
                "请重新扫描；如果持续发生，请打开日志并提供诊断信息。",
                innerException: ocrException), sessionDiagnostics, terminalSnapshot, observedWindow);
        }

        Report(progress, counters, $"完成：输出 {ordered.Count} 条，失败 {counters.Failed} 条。");
        return new ScanSessionResult
        {
            OutputDirectory = outputDir,
            ExportFile = exportFile,
            Items = ordered,
            Visited = counters.Visited,
            Queued = counters.Queued,
            Completed = counters.Completed,
            Failed = counters.Failed,
            Partial = partial,
            TerminationCode = terminationCode,
            Diagnostics = sessionDiagnostics
        };
    }

}
