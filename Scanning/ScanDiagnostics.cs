namespace ZZZScannerNext.Scanning;

public interface IScanDiagnosticException
{
    IReadOnlyDictionary<string, object?> DiagnosticDetails { get; }
}

public sealed class ScanSessionDiagnostics
{
    public string? ClientKind { get; init; }
    public int ClientWidth { get; init; }
    public int ClientHeight { get; init; }
    public int Dpi { get; init; }
    public string CaptureMode { get; init; } = "";
    public string VisualProfileId { get; init; } = "";
    public string PreflightState { get; init; } = "";
    public string VisualTransformClass { get; init; } = "";
    public int AnchorScore { get; init; }
    public int GridScore { get; init; }
    public bool WarehouseHeaderDetected { get; init; }
    public int HeaderScore { get; init; }
    public int GridStructureScore { get; init; }
    public int LayoutScore { get; init; }
    public bool InventoryCountDetected { get; init; }
    public int CountConsensusFrames { get; init; }
    public int HueDelta { get; init; }
    public int SaturationDeltaPct { get; init; }
    public int ValueDeltaPct { get; init; }
}

// This is the render client at startup, never a screen resolution, window
// title, monitor identifier, process name or an account attribute.
internal sealed record ScanWindowObservation(string ClientKind, string Mode, int Width, int Height, int Dpi)
{
    internal static ScanWindowObservation From(GameWindow target) =>
        new(target.IsCloud ? "cloud" : "local", target.WindowMode,
            target.ClientScreenRect.Width, target.ClientScreenRect.Height, target.Dpi);

    internal string ProgressLine => FormattableString.Invariant(
        $"SCAN_WINDOW clientKind={ClientKind} windowMode={Mode} clientWidth={Width} clientHeight={Height} dpi={Dpi}");

    internal IReadOnlyDictionary<string, object?> Fields => new Dictionary<string, object?>
    {
        ["clientKind"] = ClientKind,
        ["windowMode"] = Mode,
        ["clientWidth"] = Width,
        ["clientHeight"] = Height,
        ["dpi"] = Dpi,
    };
}

internal static class ScanDiagnosticDetails
{
    public static IReadOnlyDictionary<string, object?> Session(ScanSessionDiagnostics diagnostics)
    {
        return new Dictionary<string, object?>
        {
            ["clientKind"] = diagnostics.ClientKind,
            ["preflightState"] = diagnostics.PreflightState,
            ["visualTransformClass"] = diagnostics.VisualTransformClass,
            ["anchorScore"] = diagnostics.AnchorScore,
            ["gridScore"] = diagnostics.GridScore,
            ["warehouseHeaderDetected"] = diagnostics.WarehouseHeaderDetected,
            ["headerScore"] = diagnostics.HeaderScore,
            ["gridStructureScore"] = diagnostics.GridStructureScore,
            ["layoutScore"] = diagnostics.LayoutScore,
            ["inventoryCountDetected"] = diagnostics.InventoryCountDetected,
            ["countConsensusFrames"] = diagnostics.CountConsensusFrames,
            ["hueDelta"] = diagnostics.HueDelta,
            ["saturationDeltaPct"] = diagnostics.SaturationDeltaPct,
            ["valueDeltaPct"] = diagnostics.ValueDeltaPct,
            ["clientWidth"] = diagnostics.ClientWidth,
            ["clientHeight"] = diagnostics.ClientHeight,
            ["dpi"] = diagnostics.Dpi,
            ["captureMode"] = diagnostics.CaptureMode,
            ["visualProfileId"] = diagnostics.VisualProfileId
        };
    }

    public static IReadOnlyDictionary<string, object?> Merge(
        IReadOnlyDictionary<string, object?> primary,
        IReadOnlyDictionary<string, object?> secondary)
    {
        var result = new Dictionary<string, object?>(secondary, StringComparer.Ordinal);
        foreach (var (key, value) in primary)
        {
            result[key] = value;
        }

        return result;
    }

    public static IReadOnlyDictionary<string, object?> Preflight(
        string preflightState,
        string visualTransformClass,
        int anchorScore,
        int gridScore,
        bool warehouseHeaderDetected,
        int headerScore,
        int gridStructureScore,
        int layoutScore,
        bool inventoryCountDetected,
        int countConsensusFrames,
        int hueDelta,
        int saturationDeltaPct,
        int valueDeltaPct,
        int stableFrames,
        int requiredStableFrames,
        int clientWidth,
        int clientHeight,
        int dpi,
        string captureMode,
        string visualProfileId,
        CaptureHealthResult? captureHealth = null,
        WarehouseHeaderProbeResult? headerObservation = null)
    {
        var details = new Dictionary<string, object?>
        {
            ["preflightState"] = preflightState,
            ["visualTransformClass"] = visualTransformClass,
            ["anchorScore"] = anchorScore,
            ["gridScore"] = gridScore,
            ["warehouseHeaderDetected"] = warehouseHeaderDetected,
            ["headerScore"] = headerScore,
            ["gridStructureScore"] = gridStructureScore,
            ["layoutScore"] = layoutScore,
            ["inventoryCountDetected"] = inventoryCountDetected,
            ["countConsensusFrames"] = countConsensusFrames,
            ["hueDelta"] = hueDelta,
            ["saturationDeltaPct"] = saturationDeltaPct,
            ["valueDeltaPct"] = valueDeltaPct,
            ["stableFrames"] = stableFrames,
            ["requiredStableFrames"] = requiredStableFrames,
            ["clientWidth"] = clientWidth,
            ["clientHeight"] = clientHeight,
            ["dpi"] = dpi,
            ["captureMode"] = captureMode,
            ["visualProfileId"] = visualProfileId
        };
        if (preflightState is "inventory_screen_unreadable" or "inventory_screen_not_detected")
            details["supportsEnglishWarehouseUi"] = true;

        // These are observations, not failure defaults. In particular, an early
        // geometry rejection has no capture, and an unhealthy capture has no OCR.
        if (captureHealth is { } health)
        {
            details["captureHealthy"] = health.Passed;
            details["captureScore"] = health.Score;
        }
        if (headerObservation is { } header)
        {
            details["titleEditDistance"] = header.TitleEditDistance;
            if (float.IsFinite(header.Confidence))
                details["headerConfidencePermille"] = (int)Math.Round(Math.Clamp(header.Confidence, 0f, 1f) * 1000);
            details["usedNormalizedImage"] = header.UsedNormalizedImage;
        }
        return details;
    }

    public static IReadOnlyDictionary<string, object?> PanelCapture(
        int? logicalRow,
        int visualRow,
        int column,
        int maxColumns,
        int visibleRois,
        int totalRois,
        string? firstMissingRoi,
        int? referenceLuma,
        int? candidateLuma,
        int? lumaDelta,
        int? allowedLumaDelta,
        int? edgeDensityPermille,
        int? minimumEdgeDensityPermille,
        string acceptGateReason,
        bool sawPanelChange,
        bool selectionChanged,
        int stableFrames,
        int requiredStableFrames,
        int attempts,
        int frameCount,
        int clientWidth,
        int clientHeight,
        int dpi,
        string captureMode,
        string visualProfileId,
        int? selectionStableFrames = null,
        bool? preselectedTargetEvidence = null,
        bool? preselectedSelectionPresent = null,
        bool? selectionRoundTripReady = null)
    {
        return new Dictionary<string, object?>
        {
            ["logicalRow"] = logicalRow,
            ["visualRow"] = visualRow,
            ["column"] = column,
            ["maxColumns"] = maxColumns,
            ["visibleRois"] = visibleRois,
            ["totalRois"] = totalRois,
            ["firstMissingRoi"] = firstMissingRoi,
            ["referenceLuma"] = referenceLuma,
            ["candidateLuma"] = candidateLuma,
            ["lumaDelta"] = lumaDelta,
            ["allowedLumaDelta"] = allowedLumaDelta,
            ["edgeDensityPermille"] = edgeDensityPermille,
            ["minimumEdgeDensityPermille"] = minimumEdgeDensityPermille,
            ["acceptGateReason"] = acceptGateReason,
            ["sawPanelChange"] = sawPanelChange,
            ["selectionChanged"] = selectionChanged,
            ["stableFrames"] = stableFrames,
            ["selectionStableFrames"] = selectionStableFrames,
            ["requiredSelectionStableFrames"] = selectionStableFrames is null ? null : PanelTargetEvidenceGate.RequiredStableFrames,
            ["preselectedTargetEvidence"] = preselectedTargetEvidence,
            ["preselectedSelectionPresent"] = preselectedSelectionPresent,
            ["selectionRoundTripReady"] = selectionRoundTripReady,
            ["requiredStableFrames"] = requiredStableFrames,
            ["attempts"] = attempts,
            ["frameCount"] = frameCount,
            ["clientWidth"] = clientWidth,
            ["clientHeight"] = clientHeight,
            ["dpi"] = dpi,
            ["captureMode"] = captureMode,
            ["visualProfileId"] = visualProfileId
        };
    }

    public static IReadOnlyDictionary<string, object?> Terminal(ScanTerminalSnapshot snapshot)
    {
        return new Dictionary<string, object?>
        {
            ["partial"] = snapshot.Partial,
            ["items"] = snapshot.Items,
            ["visited"] = snapshot.Visited,
            ["queued"] = snapshot.Queued,
            ["completed"] = snapshot.Completed,
            ["failed"] = snapshot.Failed,
            ["terminationCode"] = snapshot.TerminationCode
        };
    }

    public static Dictionary<string, object?> RowScroll(
        string direction,
        int tick,
        int maximumTicks,
        int sample,
        RowAdvanceDecision decision,
        int noMoveScore,
        int oneRowScore,
        int twoRowScore,
        int bestScore,
        int secondScore,
        int margin,
        int movedDistance,
        int frameDistance,
        string observationPhase,
        int settleSamples,
        double settleElapsedMilliseconds,
        string reason,
        int? scrollbarDeltaPixels = null,
        double scrollbarPixelsPerRow = 0,
        ScanController.ScrollbarThumbProbe before = default,
        ScanController.ScrollbarThumbProbe observed = default,
        int clientTop = 0)
    {
        var details = new Dictionary<string, object?>
        {
            ["phase"] = "row_scroll",
            ["direction"] = direction,
            ["tick"] = tick,
            ["maximumTicks"] = maximumTicks,
            ["sample"] = sample,
            ["decision"] = decision.ToString(),
            ["noMoveScore"] = noMoveScore,
            ["oneRowScore"] = oneRowScore,
            ["twoRowScore"] = twoRowScore,
            ["bestScore"] = bestScore,
            ["secondScore"] = secondScore,
            ["margin"] = margin,
            ["movedDistance"] = movedDistance,
            ["frameDistance"] = frameDistance,
            ["observationPhase"] = observationPhase,
            ["settleSamples"] = settleSamples,
            ["settleElapsedMs"] = Math.Round(settleElapsedMilliseconds, 1),
            ["elapsedMs"] = (long)Math.Round(settleElapsedMilliseconds),
            ["reason"] = reason
        };
        // Existing whitelisted fields, relative to the game client. Omit
        // missing probes rather than suggesting a zero-height thumb.
        details["positionFound"] = observed.Found;
        if (before.Found)
        {
            details["expectedThumbStart"] = before.StartY - clientTop;
            details["expectedThumbEnd"] = before.EndY - clientTop;
        }
        if (observed.Found)
        {
            details["actualThumbStart"] = observed.StartY - clientTop;
            details["actualThumbEnd"] = observed.EndY - clientTop;
        }
        if (scrollbarDeltaPixels is int delta)
        {
            details["scrollbarDeltaPixels"] = Math.Min(Math.Abs((long)delta), 20000);
            details["scrollbarDirection"] = delta == 0 ? "stationary" : delta > 0 ? direction : direction == "down" ? "up" : "down";
        }
        if (scrollbarPixelsPerRow > 0 && scrollbarPixelsPerRow <= 20000)
            details["scrollbarPixelsPerRowMilli"] = (long)Math.Round(scrollbarPixelsPerRow * 1000);
        return details;
    }

    public static IReadOnlyDictionary<string, object?>? FromException(Exception exception)
    {
        return exception is IScanDiagnosticException diagnostic ? diagnostic.DiagnosticDetails : null;
    }
}
