using System.Diagnostics;
using System.Drawing;

namespace ZZZScannerNext.Scanning;

public sealed partial class ScanController
{
    // Sparse local marking only. Leave the last row to the ordinary signed shift.
    internal const int BulkAdvanceMaxRows = 6;
    internal const int BulkAdvanceStableFrames = 3;
    internal const int BulkAdvanceMaxSettleMilliseconds = 1800;
    internal const int BulkAdvanceDetentIntervalMilliseconds = 100;
    internal const double BulkAdvanceMaxResidualRows = 0.35;

    // At smaller pitches quantisation alone can account for most of a row.
    internal static bool CanAdvanceGap(bool cloud, int remaining, double pitch) =>
        !cloud && remaining >= 3 && double.IsFinite(pitch) && pitch >= 3;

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
        if (!before.Found || !after.Found || !double.IsFinite(pixelsPerRow) || pixelsPerRow < 3 ||
            requestedRows is < 2 or > BulkAdvanceMaxRows)
        {
            return false;
        }

        var beforeHeight = before.EndY - before.StartY;
        var afterHeight = after.EndY - after.StartY;
        if (beforeHeight <= 0 || afterHeight <= 0 || Math.Abs(beforeHeight - afterHeight) > 1)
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

    // Caller has suspended the old position. Never retry a detent, infer a
    // distance from the wheel count or rebase on an unconfirmed frame.
    private static async Task<(int Rows, ScrollbarThumbProbe Thumb, string? Issue)> AdvanceMarkGapAsync(
        GameWindow window, ScanProfile profile, Rectangle grid, int rowCount,
        ScrollbarThumbProbe before, double pitch, int requested, ScanLog log,
        Action guard, CancellationToken token)
    {
        var neutral = ListNeutralPoint(window, profile, grid);
        var wheel = ScanPointerRoute.WheelPoint(grid, profile.VisibleColumns, neutral, window.LastPointerPosition);
        var delta = profile.ScrollWheelDelta != 0 ? profile.ScrollWheelDelta : profile.ScrollTickDelta;
        if (delta >= 0 || !before.Found || !CanAdvanceGap(window.IsCloud, requested + 1, pitch)
            || requested > BulkAdvanceMaxRows) return (0, default, "position_unclear");
        var priorGrid = CaptureViewportSignatures(window, profile, grid, rowCount, null).Grid;
        window.MoveCursor(wheel);
        await Task.Delay(Math.Max(VerifiedScrollHoverSettleMilliseconds, 40), token);
        guard();
        var start = CaptureScrollbarThumbProbe(window, profile, includeThumbEnds: true);
        if (!start.Found || start.CenterY != before.CenterY)
            return (0, default, "position_unclear");
        for (var i = 0; i < requested; i++)
        {
            guard();
            window.MouseWheel(delta);
            await Task.Delay(i + 1 == requested ? 120 : BulkAdvanceDetentIntervalMilliseconds, token);
        }
        guard();
        window.MoveCursor(neutral);
        var watch = Stopwatch.StartNew();
        var previous = before;
        var stable = 0;
        while (watch.ElapsedMilliseconds < BulkAdvanceMaxSettleMilliseconds)
        {
            await Task.Delay(Math.Max(35, profile.LoadPollMs), token);
            guard();
            var currentGrid = CaptureViewportSignatures(window, profile, grid, rowCount, null).Grid;
            var thumb = CaptureScrollbarThumbProbe(window, profile, includeThumbEnds: true);
            stable = thumb.Found && previous.Found && thumb.CenterY > before.CenterY &&
                thumb.StartY == previous.StartY && thumb.EndY == previous.EndY &&
                SignatureDistance(priorGrid, currentGrid) <= RowScrollCoordinator.StableFrameTolerance
                ? stable + 1 : 0;
            priorGrid = currentGrid;
            previous = thumb;
            if (stable < BulkAdvanceStableFrames) continue;
            var accepted = TryEstimateBulkRowsAdvanced(before, thumb, pitch, requested,
                out var rows, out _, out var residual);
            log.WriteEvent("MARK_SCROLL_GAP",
                $"requested={requested}, observed={rows}, residual={residual:F2}, pitch={pitch:F2}");
            return accepted ? (rows, thumb, null) : (0, default, "position_unclear");
        }
        return (0, default, "grid_moving");
    }
}
