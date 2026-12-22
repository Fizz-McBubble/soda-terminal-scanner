using System.Diagnostics;
using System.Drawing;

namespace ZZZScannerNext.Scanning;

public sealed partial class ScanController
{
    // A small, fixed batch keeps scrollbar quantization below half a row and
    // keeps wheel delivery bounded on remote/cloud desktops as well.
    internal const int BulkAdvanceMaxRows = 8;
    internal const int BulkAdvanceStableFrames = 3;
    internal const int BulkAdvanceMaxSettleMilliseconds = 1800;
    // The game animates wheel scrolling and drops most detents when they are
    // injected as a rapid 20 ms burst. Space them out so all eight notches are
    // actually delivered instead of only the first two rows moving.
    internal const int BulkAdvanceDetentIntervalMilliseconds = 100;
    internal const double BulkAdvanceMaxResidualRows = 0.35;

    private sealed record BulkAdvanceOutcome(
        bool Success,
        int RowsAdvanced,
        ScrollbarThumbProbe VerifiedThumb,
        string? Issue,
        string Message);

    /// <summary>
    /// Derive an integer row displacement only when the observed thumb travel
    /// lands convincingly close to a whole number of calibrated row pitches.
    /// Ambiguous or out-of-range travel is rejected instead of guessed.
    /// </summary>
    internal static bool TryEstimateBulkRowsAdvanced(
        ScrollbarThumbProbe before,
        ScrollbarThumbProbe after,
        double pixelsPerRow,
        int requestedRows,
        out int rowsAdvanced,
        out double estimatedRows,
        out double residualRows)
    {
        rowsAdvanced = 0;
        estimatedRows = 0;
        residualRows = double.PositiveInfinity;
        if (!before.Found || !after.Found || !double.IsFinite(pixelsPerRow) || pixelsPerRow < 1 ||
            requestedRows < 1)
        {
            return false;
        }

        var beforeHeight = before.EndY - before.StartY;
        var afterHeight = after.EndY - after.StartY;
        if (Math.Abs(beforeHeight - afterHeight) > 2)
        {
            return false;
        }

        var delta = after.CenterY - before.CenterY;
        if (delta <= 0)
        {
            return false;
        }

        estimatedRows = delta / pixelsPerRow;
        var rounded = (int)Math.Round(estimatedRows, MidpointRounding.AwayFromZero);
        residualRows = Math.Abs(estimatedRows - rounded);
        if (rounded < 1 || rounded > requestedRows || residualRows > BulkAdvanceMaxResidualRows)
        {
            return false;
        }

        rowsAdvanced = rounded;
        return true;
    }

    private static async Task<BulkAdvanceOutcome> ScrollSafeBandBulkAdvanceAsync(
        GameWindow window,
        ScanProfile profile,
        Rectangle listGridRect,
        IReadOnlyList<Rectangle> rowSignatureRects,
        int visibleTopLogicalRow,
        int maxVisibleTop,
        int requestedRows,
        ScanLog scanLog,
        int scrollTickDelayOverrideMs,
        CancellationToken token)
    {
        BulkAdvanceOutcome Fail(string issue, string message) => new(false, 0, default, issue, message);
        if (requestedRows < 2 || requestedRows > BulkAdvanceMaxRows ||
            visibleTopLogicalRow + requestedRows > maxVisibleTop)
        {
            return Fail("row_uncertain", "bulk advance request exceeds its safe bounds");
        }

        var configuredDelta = profile.ScrollWheelDelta != 0 ? profile.ScrollWheelDelta : profile.ScrollTickDelta;
        var delta = configuredDelta;
        if (delta >= 0)
        {
            return Fail("row_uncertain", "bulk advance requires the configured downward wheel detent");
        }

        var neutralPoint = ListNeutralPoint(window, profile, listGridRect);
        var wheelPoint = ScanPointerRoute.WheelPoint(listGridRect, profile.VisibleColumns,
            neutralPoint, window.LastPointerPosition);
        var pollMilliseconds = Math.Max(10, profile.LoadPollMs);
        var baseTickDelay = EffectiveScrollTickDelay(profile, scrollTickDelayOverrideMs);
        ViewportSignatures ReadViewport() =>
            CaptureViewportSignatures(window, profile, listGridRect, rowSignatureRects.Count, null);

        var beforeViewport = ReadViewport();
        var beforeScrollbar = CaptureScrollbarThumbProbe(window, profile, includeThumbEnds: true);
        var pixelsPerRow = ScrollbarPixelsPerLogicalRow(window, profile, beforeScrollbar, maxVisibleTop);
        scanLog.WriteEvent("BULK_SCROLL_START",
            $"direction=down, fromTop={visibleTopLogicalRow}, requestedRows={requestedRows}, maxVisibleTop={maxVisibleTop}, " +
            $"delta={delta}, detentIntervalMs={BulkAdvanceDetentIntervalMilliseconds}, scrollTickDelayMs={baseTickDelay}, " +
            $"pitch={pixelsPerRow:F3}, beforeThumb={beforeScrollbar.StartY}-{beforeScrollbar.EndY}, wheelPoint={wheelPoint}, neutralPoint={neutralPoint}");
        if (!beforeScrollbar.Found || pixelsPerRow < 1)
        {
            return Fail("position_unclear", "scrollbar calibration was unavailable for bulk advance");
        }

        var watch = Stopwatch.StartNew();
        window.MoveCursor(wheelPoint);
        await Task.Delay(Math.Max(VerifiedScrollHoverSettleMilliseconds, 40), token);
        for (var detent = 1; detent <= requestedRows; detent++)
        {
            window.MouseWheel(delta);
            if (detent < requestedRows)
            {
                await Task.Delay(BulkAdvanceDetentIntervalMilliseconds, token);
            }
        }

        // Let the batch be consumed while the pointer remains on the list,
        // then release it and wait for both image signatures and thumb to stop.
        await Task.Delay(Math.Max(baseTickDelay, 120), token);
        window.MoveCursor(neutralPoint);
        var previousGrid = beforeViewport.Grid;
        var latestThumb = beforeScrollbar;
        var stableFrames = 0;
        var observedMotion = false;
        var lastGridDistance = int.MaxValue;
        var lastFrameDistance = int.MaxValue;
        var latestObservedMotion = false;
        while (watch.ElapsedMilliseconds < BulkAdvanceMaxSettleMilliseconds)
        {
            await Task.Delay(pollMilliseconds, token);
            var viewport = ReadViewport();
            var thumb = CaptureScrollbarThumbProbe(window, profile, includeThumbEnds: true);
            var frameDistance = SignatureDistance(previousGrid, viewport.Grid);
            var gridMovedFromStart = SignatureDistance(beforeViewport.Grid, viewport.Grid);
            var thumbMovedFromStart = thumb.Found && thumb.CenterY > beforeScrollbar.CenterY;
            var motionNow = thumbMovedFromStart || gridMovedFromStart > RowScrollCoordinator.StableFrameTolerance;
            observedMotion |= motionNow;
            var thumbStill = thumb.Found && latestThumb.Found && thumb.CenterY == latestThumb.CenterY &&
                Math.Abs((thumb.EndY - thumb.StartY) - (latestThumb.EndY - latestThumb.StartY)) <= 1;
            var stableNow = motionNow && observedMotion && frameDistance <= RowScrollCoordinator.StableFrameTolerance && thumbStill;
            stableFrames = stableNow ? stableFrames + 1 : 0;
            lastGridDistance = gridMovedFromStart;
            lastFrameDistance = frameDistance;
            latestObservedMotion = motionNow;
            previousGrid = viewport.Grid;
            latestThumb = thumb;
            scanLog.WriteEvent("BULK_SCROLL_FRAME",
                $"fromTop={visibleTopLogicalRow}, requestedRows={requestedRows}, elapsedMs={watch.ElapsedMilliseconds}, " +
                $"gridDistance={gridMovedFromStart}, frameDistance={frameDistance}, thumb={thumb.StartY}-{thumb.EndY}, " +
                $"thumbDelta={ScrollbarDelta(beforeScrollbar, thumb)}, motion={motionNow}, stableFrames={stableFrames}/{BulkAdvanceStableFrames}");
            if (stableFrames >= BulkAdvanceStableFrames) break;
        }
        watch.Stop();

        if (stableFrames < BulkAdvanceStableFrames)
        {
            scanLog.WriteEvent("BULK_SCROLL_REJECTED",
                $"fromTop={visibleTopLogicalRow}, requestedRows={requestedRows}, issue=grid_moving, elapsedMs={watch.ElapsedMilliseconds}, " +
                $"observedMotion={observedMotion}, stableFrames={stableFrames}, gridDistance={lastGridDistance}, frameDistance={lastFrameDistance}");
            return Fail("grid_moving", "bulk scroll did not reach a stable position");
        }

        if (!TryEstimateBulkRowsAdvanced(beforeScrollbar, latestThumb, pixelsPerRow, requestedRows,
                out var rowsAdvanced, out var estimatedRows, out var residualRows))
        {
            scanLog.WriteEvent("BULK_SCROLL_REJECTED",
                $"fromTop={visibleTopLogicalRow}, requestedRows={requestedRows}, issue=position_unclear, elapsedMs={watch.ElapsedMilliseconds}, " +
                $"thumbBefore={beforeScrollbar.StartY}-{beforeScrollbar.EndY}, thumbAfter={latestThumb.StartY}-{latestThumb.EndY}, " +
                $"thumbDelta={ScrollbarDelta(beforeScrollbar, latestThumb)}, pitch={pixelsPerRow:F3}, estimatedRows={estimatedRows:F3}, residualRows={residualRows:F3}");
            return Fail("position_unclear", "bulk scroll displacement did not resolve to a safe whole number of rows");
        }

        scanLog.WriteEvent("BULK_SCROLL_DONE",
            $"direction=down, fromTop={visibleTopLogicalRow}, toTop={visibleTopLogicalRow + rowsAdvanced}, requestedRows={requestedRows}, " +
            $"rowsAdvanced={rowsAdvanced}, elapsedMs={watch.ElapsedMilliseconds}, thumbBefore={beforeScrollbar.StartY}-{beforeScrollbar.EndY}, " +
            $"thumbAfter={latestThumb.StartY}-{latestThumb.EndY}, thumbDelta={ScrollbarDelta(beforeScrollbar, latestThumb)}, " +
            $"pitch={pixelsPerRow:F3}, estimatedRows={estimatedRows:F3}, residualRows={residualRows:F3}, stableFrames={stableFrames}");
        return new(true, rowsAdvanced, latestThumb, null,
            $"bulk-confirmed down movement of {rowsAdvanced} row(s) from {visibleTopLogicalRow}");
    }
}
