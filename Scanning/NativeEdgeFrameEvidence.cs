using Thumb = ZZZScannerNext.Scanning.ScanController.ScrollbarThumbProbe;

namespace ZZZScannerNext.Scanning;

// Keep the baseline and adjacent comparisons distinct. An animation may stop
// at a different position, or return to its origin before hover is released.
internal readonly record struct NativeEdgeFrameEvidence(
    RowAdvanceEvidence Position,
    NativeEdgePhaseDifference FromBaseline,
    NativeEdgePhaseDifference FromPrevious,
    int? StartDelta, int? EndDelta, int? CenterDelta,
    bool FrameStable)
{
    public bool Stationary => Position is { Strong: true, Decision: RowAdvanceDecision.NoMove }
        && StartDelta == 0 && EndDelta == 0 && CenterDelta == 0 && FromBaseline.Stable;

    public static NativeEdgeFrameEvidence Measure(
        RowAdvanceEvidence structural, double pixelsPerRow,
        Thumb origin, Thumb previous, Thumb current,
        NativeEdgePhase baselinePhase, NativeEdgePhase previousPhase, NativeEdgePhase currentPhase)
    {
        var baseline = NativeEdgePhaseProbe.Compare(baselinePhase, currentPhase);
        var adjacent = previousPhase == baselinePhase
            ? baseline : NativeEdgePhaseProbe.Compare(previousPhase, currentPhase);
        var found = origin.Found && current.Found;
        return new(
            NativeEdgePositionPolicy.Resolve(structural, origin, current, pixelsPerRow, baseline.Stable),
            baseline, adjacent,
            found ? current.StartY - origin.StartY : null,
            found ? current.EndY - origin.EndY : null,
            found ? current.CenterY - origin.CenterY : null,
            adjacent.Stable && previous.Found && current.Found
                && previous.StartY == current.StartY && previous.EndY == current.EndY);
    }

    // Local failure/probe replay only. No screen coordinates, hashes or pixels.
    public string Describe(int sample, int elapsedMs, bool release) =>
        $"sample={sample}, elapsedMs={elapsedMs}, release={release}, " +
        $"startDelta={Relative(StartDelta)}, endDelta={Relative(EndDelta)}, centerDelta={Relative(CenterDelta)}, " +
        $"baselinePermille={FromBaseline.ChangedPermille}, baselineMax={FromBaseline.MaximumDelta}, baselineStable={FromBaseline.Stable}, " +
        $"adjacentPermille={FromPrevious.ChangedPermille}, adjacentMax={FromPrevious.MaximumDelta}, adjacentStable={FromPrevious.Stable}, " +
        $"frameStable={FrameStable}, scores={Position.NoMoveScore}/{Position.OneRowScore}/{Position.TwoRowScore}, " +
        $"distance={Position.MovedDistance}, decision={Position.Decision}, strong={Position.Strong}, reason={Position.Reason}";

    private static string Relative(int? delta) => delta?.ToString() ?? "unknown";
}
