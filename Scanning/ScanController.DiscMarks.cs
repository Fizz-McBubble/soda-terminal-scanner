using System.Drawing;
using System.Runtime.InteropServices;
using Soda.DiscMarks;
using ZZZScannerNext.Cleaning;
using ZZZScannerNext.Ocr;

namespace ZZZScannerNext.Scanning;

public sealed partial class ScanController
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    // The first position stays bound through OCR and marking. Only physical scrolls
    // advance it. The browser cannot provide pixel coordinates or input commands.
    private async Task SupplementGameMarksAsync(DiscMarkPlan plan, GameWindow window, ScanProfile profile,
        ScanOptions options, TraversalPositionGuard guard, ScanLog log,
        string directory, int count, R4ScanRecord origin, IOcrRecognizer recognizer, CancellationToken token)
    {
        var receipt = Path.Combine(directory, "disc-mark-result.json");
        var stop = Path.GetFullPath(Path.Combine(directory, "..", "disc-mark-stop"));
        int locked = 0, discarded = 0, visited = 0;
        void Save(string phase, string? issue = null)
        {
            var summary = plan.Receipt(phase, locked, discarded, visited);
            if (issue is not null) summary["issue"] = issue;
            var body = summary.ToJsonString();
            File.WriteAllText(receipt + ".tmp", body);
            File.Move(receipt + ".tmp", receipt, true);
        }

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
            if (targets == null) { Save("changed"); return; }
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
            var top = 1;
            foreach (var target in targets)
            {
                var row = target.Index / profile.VisibleColumns + 1;
                var column = target.Index % profile.VisibleColumns + 1;
                var (targetTop, visualRow) = MarkTargetPosition(row, totalRows, maxTop);
                while (top < targetTop)
                {
                    Guard();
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
                    visited++;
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
                // Read only the already-open panel, during the existing settling interval.
                // A swap within the approved subset follows the disc, not its old cell.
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
                var applied = await ApplySelectedMarkAsync(Read, () => ResolveSelectedMark(plan, Identify(), seen), desired =>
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
                }, ms => Task.Delay(ms, token), window.IsCloud);
                if (applied != null)
                {
                    if (applied == "locked") locked++;
                    else discarded++;
                }
                visited++;
                Save("applying");
            }
            Save("done");
        }
        catch (InvalidDataException ex) when (ex.Message is "mark_position_uncertain" or "mark_readback_uncertain" or "mark_panel_changed")
        {
            Save("changed", ex.Message switch
            {
                "mark_readback_uncertain" => "readback_uncertain",
                "mark_panel_changed" => "panel_changed",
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

    internal static string ResolveSelectedMark(DiscMarkPlan plan, string? key, HashSet<string> seen)
    {
        if (key != null && seen.Add(key))
        {
            if (plan.Lock.Contains(key)) return "locked";
            if (plan.Discard.Contains(key)) return "discarded";
        }
        throw new InvalidDataException("mark_position_uncertain");
    }

    internal static async Task<string?> ApplySelectedMarkAsync(Func<string?> read, Func<string> resolve,
        Action<string> click, Func<int, Task> wait, bool cloud = false)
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
                    var settling = wait(cloud ? 110 : 80);
                    if (!afterClick) desired = resolve();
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
