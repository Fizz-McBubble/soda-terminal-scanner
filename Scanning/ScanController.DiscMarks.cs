using System.Drawing;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using Soda.DiscMarks;
using ZZZScannerNext.Cleaning;
using ZZZScannerNext.Ocr;

namespace ZZZScannerNext.Scanning;

public sealed partial class ScanController
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    // A verified scroll is progress for the watchdog, not a checked disc.
    internal sealed class DiscMarkProgress(DiscMarkPlan plan)
    {
        private int checkedTargets, locked, discarded;

        internal void RecordTarget(string? applied)
        {
            if (checkedTargets >= plan.Total) throw new InvalidDataException("mark_position_uncertain");
            if (applied == "locked") locked++;
            else if (applied == "discarded") discarded++;
            else if (applied != null) throw new InvalidDataException("mark_position_uncertain");
            checkedTargets++;
        }

        internal JsonObject Receipt(string phase, int topRow)
        {
            var result = plan.Receipt(phase, locked, discarded, checkedTargets);
            if (phase == "applying") result["topRow"] = topRow;
            return result;
        }
    }

    private static void SaveMarkReceipt(string receipt, JsonObject summary, string? issue)
    {
        if (issue is not null) summary["issue"] = issue;
        File.WriteAllText(receipt + ".tmp", summary.ToJsonString());
        File.Move(receipt + ".tmp", receipt, true);
    }

    internal static string? CheckMarkInventory(DiscMarkPlan plan, int? observed, string directory)
    {
        if (observed == plan.WarehouseCount) return null;
        var receipt = Path.Combine(directory, "disc-mark-result.json");
        SaveMarkReceipt(receipt, plan.Receipt("changed"), observed.HasValue ? "inventory_changed" : "incomplete");
        return receipt;
    }

    // The first position stays bound through OCR and marking. Only physical scrolls
    // advance it. The browser cannot provide pixel coordinates or input commands.
    private async Task SupplementGameMarksAsync(DiscMarkPlan plan, GameWindow window, ScanProfile profile,
        ScanOptions options, TraversalPositionGuard guard, ScanLog log,
        string directory, int count, R4ScanRecord origin, IOcrRecognizer recognizer, CancellationToken token)
    {
        var receipt = Path.Combine(directory, "disc-mark-result.json");
        var stop = Path.GetFullPath(Path.Combine(directory, "..", "disc-mark-stop"));
        var progress = new DiscMarkProgress(plan);
        var top = 1;
        void Save(string phase, string? issue = null) =>
            SaveMarkReceipt(receipt, progress.Receipt(phase, top), issue);

        void Guard()
        {
            token.ThrowIfCancellationRequested();
            if (File.Exists(stop) || (GetAsyncKeyState(0x1B) & 0x8000) != 0 || !window.IsCaptureContextCurrent())
                throw new OperationCanceledException("mark_interrupted");
            window.VerifyTraversalPosition();
        }

        try
        {
            Save("matching");
            var toItem = await R4StagingWriter.CreateMarkReaderAsync();
            var targets = R4StagingWriter.ResolveMarkTargets(plan, count, toItem(origin));
            if (targets == null)
            {
                Save("changed", count != plan.WarehouseCount ? "inventory_changed" :
                    R4StagingWriter.ReadyMarkIdentity(toItem(origin)) == null ? "identity_uncertain" : "order_mismatch");
                return;
            }
            // Only the already inspected first cell can be excluded by the resolver.
            if (targets.Length < plan.Total) progress.RecordTarget(null);
            if (targets.Length == 0) { Save("done"); return; }
            Guard();
            Save("applying");
            var totalRows = (count + profile.VisibleColumns - 1) / profile.VisibleColumns;
            var maxTop = Math.Max(1, totalRows - profile.VisibleRows + 1);
            var grid = ProfileRectangleOrFallback(window, profile, "listGridRect", BuildListGridFallback(window, profile, 4, 9));
            var rows = BuildVisualRowSignatureRects(grid, 4);
            var panel = window.ToScreenRectangle(profile.Rectangle("detailPanel"));
            var geometry = new DiscMarkGeometry(window.ClientScreenRect);
            var rois = PpOcrV6DetailGeometry.ResolveProductionRois(
                panel.Size, PpOcrV6DetailGeometry.LoadProductionRois(), window.IsCloud);
            var cleaner = new DriveDiscCleaner(_wikiData);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var equippedBadge = geometry.EquippedBadge;
            var offset = profile.Point("driveDiscOffset");
            var step = profile.Point("driveDiscStep");
            var client = window.ClientScreenRect;
            foreach (var target in targets)
            {
                var row = target.Index / profile.VisibleColumns + 1;
                var column = target.Index % profile.VisibleColumns + 1;
                var (targetTop, visualRow) = MarkTargetPosition(row, totalRows, maxTop);
                while (top < targetTop)
                {
                    // Empty rows before the next target do not need a full
                    // hover/release proof one by one. Move a small batch and
                    // bind its exact position from the scrollbar displacement,
                    // leaving at least one row for the existing strict
                    // single-row path to confirm before the target is clicked.
                    var remaining = targetTop - top;
                    Guard();
                    if (!window.IsCloud && remaining >= 3)
                    {
                        var thumb = CaptureScrollbarThumbProbe(window, profile, includeThumbEnds: true);
                        var pitch = ScrollbarPixelsPerLogicalRow(window, profile, thumb, maxTop);
                        if (CanAdvanceGap(window.IsCloud, remaining, pitch))
                        {
                            Guard();
                            guard.SuspendForAdvance();
                            var gap = await AdvanceMarkGapAsync(window, profile, grid, rows.Length, thumb, pitch,
                                Math.Min(BulkAdvanceMaxRows, remaining - 1), log, Guard, token);
                            if (gap.Issue != null) { Save("changed", gap.Issue); return; }
                            top += gap.Rows;
                            guard.BindVerifiedPosition(top, gap.Thumb);
                            Save("applying");
                            continue;
                        }
                    }
                    guard.SuspendForAdvance();
                    var shift = await ScrollSafeBandOneRowWithRetryAsync(window, profile, options.ScrollAcceptMode,
                        grid, rows, top, maxTop, false, log, options.ScrollTickDelayOverrideMs, token);
                    if (!shift.Success || shift.RowsAdvanced != 1 || top >= maxTop)
                    {
                        var cause = shift.DiagnosticDetails?.GetValueOrDefault("releaseCause") as string;
                        Save("changed", cause ?? "row_uncertain");
                        return;
                    }
                    guard.BindVerifiedPosition(++top, shift.VerifiedThumb);
                    Save("applying");
                }
                Guard();
                if (top != targetTop) throw new InvalidDataException("mark_position_uncertain");
                var anchor = window.ToScreenPoint(new PointF(offset.X + step.X * column,
                    offset.Y + step.Y * visualRow));
                var point = DriveDiscSelectionGeometry.Center(anchor, client, profile);
                var card = SelectionProbeRect(window, point, profile);
                void Park() => window.MoveCursor(geometry.Park);
                window.LeftClick(point, 70);
                Park();
                string? Read()
                {
                    Guard();
                    using var badge = window.CaptureFrame(equippedBadge);
                    if (!Unoccupied(badge)) return null;
                    return DiscGameMarkProbe.Read(window, card);
                }
                // Read only the already-open panel. After a selection the game fades
                // the detail in, so the first readable button state can precede the
                // final panel pixels. Wait for consecutive matching render frames
                // before taking the baseline used to authorize the mark click.
                ImageSignature[]? signature = null;
                string? Identify()
                {
                    Guard();
                    if (DetectRarityAround(window, profile, anchor).Rarity != "S") return null;
                    using var image = window.Capture(panel);
                    signature = CreateSignatures(image, rois);
                    var ocr = PpOcrV6DetailGeometry.ExpandForUpstreamCleaner(recognizer.Recognize(image, rois));
                    if (ocr.Count == 0) return null;
                    var title = RecoverWrappedDiscTitle(recognizer, image, rois, ocr[0], _wikiData.DiscNames, token);
                    try
                    {
                        var sequence = target.Index + 1;
                        var export = cleaner.Clean(sequence, "S", title is null ? ocr : WithDiscTitle(ocr, title.Combined));
                        KeepRawDiscTitle(export, ocr, title);
                        // This transient parse provides identity only. Live marks are read separately.
                        var absent = new LockStateEvidence.Sample("not_captured", null, 0, "identity");
                        var record = new R4ScanRecord(sequence, export, ocr, "", "", "",
                            new LockStateEvidence.Combined(null, absent, absent, "identity")) { WrappedTitle = title };
                        return R4StagingWriter.ReadyMarkIdentity(toItem(record));
                    }
                    catch (Exception ex) when (ex is InvalidDataException or DriveDiscPartialParseException)
                    {
                        return null;
                    }
                }
                var applied = await ApplySelectedMarkAsync(Read, () => ResolveSelectedMark(plan, target.Index, Identify(), seen), desired =>
                {
                    Guard();
                    using var current = window.CaptureFrame(panel);
                    if (signature is null || !AreProbesStable(signature, CreateSignatures(current, rois)))
                        throw new InvalidDataException("mark_panel_changed");
                    Guard();
                    if (window.ClientScreenRect != client || Read() != "clear")
                        throw new InvalidDataException("mark_panel_changed");
                    window.ClickDiscMark(geometry, desired);
                    Park();
                }, ms => Task.Delay(ms, token), window.IsCloud,
                    () => WaitForMarkPanelStableAsync(window, panel, rois, Guard, token));
                progress.RecordTarget(applied);
                Save("applying");
            }
            Save("done");
        }
        catch (InvalidDataException ex) when (ex.Message is "mark_position_uncertain" or "mark_readback_uncertain" or "mark_panel_changed" or "mark_order_mismatch" or "mark_fade_timeout")
        {
            Save("changed", ex.Message switch
            {
                "mark_readback_uncertain" => "readback_uncertain",
                "mark_panel_changed" => "panel_changed",
                "mark_order_mismatch" => "order_mismatch",
                "mark_fade_timeout" => "panel_unstable",
                _ => "identity_uncertain"
            });
        }
        catch
        {
            Save("stopped");
            throw;
        }
    }

    // A fourth-row selection scrolls the inventory unless it is already at the end.
    // Sparse marking must use the same safe rows as the full warehouse scan.
    internal static (int Top, int VisualRow) MarkTargetPosition(int row, int totalRows, int maxTop)
    {
        var top = ChooseSafeVisibleTop(row, totalRows, maxTop);
        var visual = row - top + 1;
        if (row < 1 || row > totalRows || !IsSafeBandClick(visual, top, maxTop, row))
            throw new InvalidDataException("mark_position_uncertain");
        return (top, visual);
    }

    internal static string ResolveSelectedMark(DiscMarkPlan plan, int expectedIndex, string? key, HashSet<string> seen)
    {
        // Membership in the desired set is not enough. If the game list was
        // reordered or Soda's snapshot was stale, the old cell can contain a
        // different disc that also happens to be scheduled for marking. Bind
        // the live OCR identity to this exact plan position before writing.
        if ((uint)expectedIndex >= (uint)plan.Order.Length || key == null)
            throw new InvalidDataException("mark_position_uncertain");
        if (!string.Equals(key, plan.Order[expectedIndex], StringComparison.Ordinal))
            throw new InvalidDataException("mark_order_mismatch");
        if (seen.Add(key))
        {
            if (plan.Lock.Contains(key)) return "locked";
            if (plan.Discard.Contains(key)) return "discarded";
        }
        throw new InvalidDataException("mark_position_uncertain");
    }

    private const int MarkPanelSettlePollMilliseconds = 60;
    private const int MarkPanelRequiredStableObservations = 2;
    private const int MarkPanelLocalSettleTimeoutMilliseconds = 1200;
    private const int MarkPanelCloudSettleTimeoutMilliseconds = 1800;

    // DiscMark read() can say "clear" while the detail is still fading in: the
    // buttons are readable before the artwork reaches its final luminance.
    // Sample the same detail probe rectangles as the pre-click guard and let
    // two consecutive stable observations absorb that fade. This only delays
    // capturing the identity baseline; it does not authorize any weaker guard.
    private static async Task<bool> WaitForMarkPanelStableAsync(GameWindow window, Rectangle panel,
        IReadOnlyList<Rectangle> rois, Action guard, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var timeout = window.IsCloud
            ? MarkPanelCloudSettleTimeoutMilliseconds
            : MarkPanelLocalSettleTimeoutMilliseconds;
        var started = Environment.TickCount64; // includes frame capture time
        ImageSignature[]? previous = null;
        var stableObservations = 0;
        while (Environment.TickCount64 - started < timeout)
        {
            if (previous != null) await Task.Delay(window.IsCloud ? 90 : MarkPanelSettlePollMilliseconds, token);
            guard();
            using var frame = window.CaptureFrame(panel);
            var current = CreateSignatures(frame, rois);
            if (previous is not null && AreProbesStable(previous, current))
            {
                if (++stableObservations >= MarkPanelRequiredStableObservations) return true;
            }
            else
            {
                stableObservations = 0;
            }
            previous = current;
        }
        return false;
    }

    internal static async Task<string?> ApplySelectedMarkAsync(Func<string?> read, Func<string> resolve,
        Action<string> click, Func<int, Task> wait, bool cloud = false, Func<Task<bool>>? waitForRenderStable = null)
    {
        string? desired = null;
        // Only poll while the selection or toggle is settling. After the first
        // matching frame a second, independent frame must agree, without retry.
        async Task<bool> StableAsync(string expected, bool afterClick)
        {
            // Mouse-up has already followed a 70 ms press. Poll earlier on a
            // stable client, keeping the two-frame gap and the slow-client budget.
            var delay = cloud ? 120 : afterClick ? 40 : 70;
            await wait(delay);
            var retryBudget = (cloud ? 1800 : 900) - delay;
            for (;;)
            {
                var state = read();
                if (state == expected)
                {
                    // Only read the delayed render surface. Never resend a toggle.
                    if (cloud)
                    {
                        await wait(110);
                        if (read() != expected) return false;
                    }
                    var settling = wait(cloud ? 110 : 80); // overlaps fade checks and OCR
                    if (!afterClick && waitForRenderStable is not null)
                    {
                        // Never take the OCR/visual baseline from a fade-in frame
                        // and then compare it with the fully rendered panel.
                        if (!await waitForRenderStable())
                            throw new InvalidDataException("mark_fade_timeout");
                        if (read() != expected) return false;
                    }
                    if (!afterClick) desired = resolve(); // bound to this cell
                    await settling;
                    return read() == expected;
                }
                if (state != "unknown" && !(afterClick && state == "clear")) return false;
                if (retryBudget <= 0) return false;
                var pause = Math.Min(cloud ? 80 : 50, retryBudget);
                await wait(pause);
                retryBudget -= pause;
            }
        }

        if (!await StableAsync("clear", false) || desired is not ("locked" or "discarded")) return null;
        click(desired);
        if (!await StableAsync(desired, true)) throw new InvalidDataException("mark_readback_uncertain");
        return desired;
    }

    // A small portrait beside the slot number indicates equipment.
    private static bool Unoccupied(CapturedFrame badge)
    {
        for (var y = 0; y < badge.Height; y++)
        for (var x = 0; x < badge.Width; x++)
        {
            var pixel = badge.GetPixel(x, y);
            if (Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) > 60) return false;
        }
        return true;
    }
}
