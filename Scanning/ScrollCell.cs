using System.Drawing;

namespace ZZZScannerNext.Scanning;

// A wheel transaction can use a selected cell only when a recent click names
// that cell. Never let a stale outline authorize an extra wheel tick.
internal readonly record struct ScrollCell(int Row, int Column)
{
    private static readonly SelectionAnchorPolicy Policy = new();
    internal static int ReleaseLimit => Policy.ReleaseMaxSamples;
    internal static Rectangle CaptureBounds(Rectangle rect, Rectangle client) =>
        Rectangle.Intersect(Rectangle.Inflate(rect, (int)Math.Ceiling(Policy.CaptureInflatePixels * client.Width / 1920d), 0), client);

    internal static ScrollCell? LastClick(SelectionAnchorGeometry grid, Point? click, Rectangle bounds)
    {
        if (click is not Point p || !bounds.Contains(p)) return null;
        var x = p.X - bounds.Left;
        var y = p.Y - bounds.Top;
        for (var row = 1; row <= grid.Rows; row++)
        for (var col = 1; col <= grid.Columns; col++)
        {
            var center = grid.Center(row, col);
            if (Math.Abs(x - center.X) <= grid.Step.X * .38 &&
                Math.Abs(y - center.Y) <= grid.Step.Y * .38)
                return new(row, col);
        }
        return null;
    }

    internal static ScrollCell? Detect(CapturedFrame image, SelectionAnchorGeometry grid)
    {
        return Detect(image, grid, out _);
    }

    internal static ScrollCell? Detect(CapturedFrame image, SelectionAnchorGeometry grid, out SelectionAnchorVerdict verdict)
    {
        var found = SelectionAnchorDetector.FindUnique(image, grid, Policy);
        verdict = found.Verdict;
        return found is { Unique: true, Row: int row, Column: int col } ? new(row, col) : null;
    }

    // Anchor-specific measurement from scanner-1.0.52. Keep the original
    // signatures for overlap checks and unanchored scroll transactions.
    internal static RowVisualSignature[] ReadBands(CapturedFrame frame, SelectionAnchorGeometry geometry, int x = 0, int width = 0)
    {
        int inset = (int)Math.Round(8 * geometry.ScaleX);
        var rows = new RowVisualSignature[geometry.Rows];
        for (var i = 0; i < rows.Length; i++)
            rows[i] = RowVisualSignatureExtractor.CreateAveraged(frame, new Rectangle(
                x + inset, geometry.Center(i + 1, 1).Y - (int)Math.Round(40 * geometry.ScaleY),
                (width == 0 ? frame.Width : width) - 2 * inset, Math.Max(1, (int)Math.Round(80 * geometry.ScaleY))));
        return rows;
    }

    internal static bool BaselineReady(ScrollCell? requested, ScrollCell? previous, ScrollCell? current, int distance) =>
        requested.HasValue && requested == previous && current == requested &&
        distance <= RowScrollCoordinator.StableFrameTolerance;

    internal static RowAdvanceEvidence Reconcile(ScrollCell? baseline, ScrollCell? observed,
        RowAdvanceEvidence structure, RowAdvanceEvidence combined, int? pixels, double pitch)
    {
        if (baseline is not { } start) return combined;
        var conflict = combined with { Decision = RowAdvanceDecision.Ambiguous, Strong = false,
            Reason = "insufficient_stable_confirmation" };
        // The same card must remain in view for a one-row advance.
        if (observed is null && combined.Decision == RowAdvanceDecision.Ambiguous)
            return combined; // let the existing neutral cursor recheck settle a half-step
        if (observed is not { } end || start.Column != end.Column) return conflict;
        var shift = start.Row - end.Row;
        if (shift == 0)
            return combined.Decision == RowAdvanceDecision.NoMove && structure.Strong
                && structure.Decision == RowAdvanceDecision.NoMove && pixels is null or 0
                ? combined : conflict;
        if (shift != 1 || combined.Decision == RowAdvanceDecision.TwoRows ||
            structure.Strong && structure.Decision is RowAdvanceDecision.NoMove or RowAdvanceDecision.TwoRows ||
            pixels < 0 || pitch >= 1 && pixels > pitch * 1.5 &&
            !RowAdvanceEvaluator.RoundedOne(structure, pixels, pitch))
            return conflict;
        // Two stable pre-wheel frames bind the unique outline to the last
        // click. With aligned interiors, a weak texture match or sub-pixel
        // thumb can no longer veto the same card moving exactly one row.
        // Keep strong contradictions above and require both release frames.
        if (combined.Decision == RowAdvanceDecision.OneRow) return combined;
        var second = Math.Min(structure.NoMoveScore, structure.TwoRowScore);
        return structure with { Decision = RowAdvanceDecision.OneRow, BestRows = 1,
            BestScore = structure.OneRowScore, SecondScore = second, Margin = second - structure.OneRowScore,
            Strong = false, Reason = "one_row_structurally_confirmed" };
    }
}
