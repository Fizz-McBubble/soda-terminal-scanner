namespace ZZZScannerNext.Scanning;

// Independent evidence for a normal cell click, never for a stale or preselected panel.
internal sealed class TargetOutlineProof
{
    private int _previousFrame = -1;
    private ScrollCell? _previousTarget;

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
