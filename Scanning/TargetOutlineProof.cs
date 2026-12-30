namespace ZZZScannerNext.Scanning;

// Independent evidence for a normal cell click, never for a stale or preselected panel.
internal sealed class TargetOutlineProof
{
    private int _previousFrame = -1;
    private ScrollCell? _previousTarget;

    // With three substats the last name/value pair is legitimately blank.
    // Only the normal, slower proof may use this boundary. It still needs a
    // contiguous panel plus two consecutive matches for the exact click.
    internal static bool HasCompletePanel(ScanController.VisibleRoiEvaluation layout,
        int total, int consecutiveFrames, int required) =>
        layout.ValidBoundary && (layout.Count == total || (layout.Count == 10 && total == 12))
        && consecutiveFrames >= ScanController.RequiredRoiBoundaryFrames(layout.Count, total, required);

    internal bool CanProbe(double elapsed, bool changed, bool complete, int textFrames, int required, bool selectionChanged) =>
        elapsed >= 180 && changed && complete && textFrames >= Math.Max(2, required) && selectionChanged;

    internal bool Observe(int frame, ScrollCell target, ScrollCell? clicked, ScrollCell? observed)
    {
        var match = clicked == target && observed == target;
        var confirmed = match && _previousTarget == target && _previousFrame == frame - 1;
        _previousFrame = frame;
        _previousTarget = match ? target : null;
        return confirmed;
    }
}
