namespace ZZZScannerNext.Scanning;

// Mirrors scanner-1.0.53's verify path: track the outline and the non-anchor
// measurements in parallel. A late decision never replays a wheel gesture.
internal sealed class RowReleaseProof(ScrollCell? baseline, bool cloud, double pitch)
{
    internal const int Required = 2;
    // With an already-tracked selection the outline, thumb and band positions
    // all constrain the result. Sparse marking normally has no such anchor, so
    // its only proof is that the unanchored row signatures and thumb stop
    // changing. The game's hover/scroll easing can outlast six short samples;
    // allow a bounded settling window without changing the two-agreement rule.
    internal const int UnanchoredLocalLimit = 24;
    internal int Limit => baseline.HasValue || cloud ? ScrollCell.ReleaseLimit : UnanchoredLocalLimit;
    internal int Delay(int poll, int sample) =>
        cloud ? Math.Max(poll, sample <= 3 ? 45 : 75) : sample <= 6 ? poll : Math.Max(30, poll);
    private readonly List<int> frames = [];
    private int samePosition, stableFrames, fallbackFrames;
    private int? lastDelta;
    private int lastBandDistance;
    private RowAdvanceDecision? lastDecision;
    private RowScrollObservation? previous;
    private bool conflict;
    internal string Cause { get; private set; } = "incomplete";
    internal int Frames => frames.Count;
    internal int BestStreak { get; private set; }
    internal bool Fallback { get; private set; }
    internal bool Confirmed { get; private set; }
    private ScrollCell? lastCell;

    // Independent agreement must be about the same row, not just two good frames.
    internal RowAdvanceEvidence Observe(RowAdvanceEvidence structure, RowAdvanceEvidence fused,
        RowAdvanceEvidence legacy, ScrollCell? cell, SelectionAnchorVerdict verdict, int? delta,
        int frameDistance, int bandDistance)
    {
        var final = ScrollCell.Reconcile(baseline, cell, structure, fused, delta, pitch);
        var frame = new RowScrollObservation(final, frameDistance, delta);
        var sameThumb = lastDelta == delta && delta > 0;
        var one = RowAdvanceDecision.OneRow;
        var roundedOne = RowAdvanceEvaluator.RoundedOne(structure, delta, pitch);
        var thumbOne = delta > 0 && pitch >= 1 && Math.Abs(delta.Value - pitch) <= Math.Max(1.0, pitch * .25)
            && (delta.Value <= pitch * 1.5 || roundedOne);
        var blocked = delta < 0 || pitch >= 1 && delta > pitch * 1.5 && !roundedOne ||
            structure.Strong && structure.Decision is RowAdvanceDecision.TwoRows or RowAdvanceDecision.NoMove;
        var aligned = baseline is { } start && cell is { } end &&
            start.Column == end.Column && start.Row == end.Row + 1;
        var missing = baseline.HasValue && cell is null && verdict != SelectionAnchorVerdict.Multiple;
        var contradiction = baseline.HasValue && (blocked || cell.HasValue && !aligned ||
            verdict == SelectionAnchorVerdict.Multiple);
        conflict |= contradiction;
        var consistent = aligned && !blocked && thumbOne && final.Decision == one;
        samePosition = consistent ? sameThumb && cell == lastCell ? samePosition + 1 : 1 : 0;

        // Animated highlights can move the coarse signature. Require three matching
        // outline + thumb observations and two stable changes inside the cards.
        bool motion = !frame.Stable;
        var animationProof = consistent && samePosition >= 2 &&
            bandDistance <= RowScrollCoordinator.StableFrameTolerance;
        bool stable = baseline.HasValue ? frame.Stable || animationProof :
            RowScrollCoordinator.IsAcceptanceStable(frame, previous);
        bool match = stable && final.Decision is RowAdvanceDecision.OneRow or RowAdvanceDecision.TwoRows;
        stableFrames = match ? lastDecision == final.Decision ? stableFrames + 1 : 1 : 0;

        // On a vanished outline keep measuring the original row interiors and
        // the whole grid independently. A visible contradiction vetoes fallback.
        var legacyMatch = missing && !conflict && (frame.Stable || sameThumb &&
            bandDistance <= RowScrollCoordinator.StableFrameTolerance) && thumbOne &&
            legacy.Decision == one && legacy.Strong && legacy.UsesScrollbarPosition &&
            legacy.OneRowScore <= RowAdvanceEvaluator.MatchTolerance &&
            fused.Decision == one && structure.OneRowScore <= RowAdvanceEvaluator.MatchTolerance;
        fallbackFrames = legacyMatch ? sameThumb ? fallbackFrames + 1 : 1 : 0;
        BestStreak = Math.Max(BestStreak, Math.Max(stableFrames, fallbackFrames));
        lastCell = cell;
        lastDelta = delta;
        lastBandDistance = bandDistance;
        lastDecision = final.Decision;
        previous = frame;
        var state = contradiction ? verdict == SelectionAnchorVerdict.Multiple ? 3 :
            cell.HasValue && !aligned ? 4 : 5 : missing ? 2 : match ? 1 : motion ? 6 : 7;
        frames.Add(state);
        Cause = state switch
        {
            2 => "outline_missing",
            3 => "outline_multiple",
            4 => "outline_displaced",
            5 => "position_conflict",
            6 => "grid_moving",
            7 => "position_unclear",
            _ => "incomplete"
        };
        Confirmed = stableFrames >= Required;
        if (!Confirmed && Frames == Limit && fallbackFrames >= 3)
        {
            Confirmed = Fallback = true;
            return legacy;
        }
        return final;
    }

    internal void AddDetails(IDictionary<string, object?> details, long elapsed)
    {
        if (Frames == 0) return;
        details["releaseSamples"] = Frames;
        details["releaseBandDistance"] = lastBandDistance;
        details["releaseElapsedMs"] = elapsed;
        details["releaseBestStreak"] = BestStreak;
        details["releaseHadConflict"] = conflict;
        if (!Confirmed) details["releaseCause"] = Cause;
        if (baseline is { } start)
        {
            details["releaseBaselineRow"] = start.Row;
            details["releaseBaselineColumn"] = start.Column;
        }
        if (lastCell is { } cell)
        {
            details["releaseObservedRow"] = cell.Row;
            details["releaseObservedColumn"] = cell.Column;
        }
        for (int i = 0; i < Frames; i++) details[$"releaseFrame{i+1}"] = frames[i];
    }
}
