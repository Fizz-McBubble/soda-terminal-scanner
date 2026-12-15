using System.Drawing;
using System.Runtime.InteropServices;
using Soda.DiscMarks;

namespace ZZZScannerNext.Scanning;

public sealed partial class ScanController
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    // The first position stays bound through OCR and marking. Only physical scrolls
    // advance it. The browser cannot provide pixel coordinates or input commands.
    private static async Task SupplementGameMarksAsync(DiscMarkPlan plan, GameWindow window, ScanProfile profile,
        ScanOptions options, TraversalPositionGuard guard, ScanLog log,
        string directory, int count, R4ScanRecord origin, CancellationToken token)
    {
        var receipt = Path.Combine(directory, "disc-mark-result.json");
        var stop = Path.GetFullPath(Path.Combine(directory, "..", "disc-mark-stop"));
        int locked = 0, discarded = 0, visited = 0;
        void Save(string phase)
        {
            var body = plan.Receipt(phase, locked, discarded, visited).ToJsonString();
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
            var targets = await R4StagingWriter.MatchGameMarksAsync(plan, count, origin);
            if (targets == null) { Save("changed"); return; }
            if (targets.Length == 0) { Save("done"); return; }
            Guard();
            Save("applying");
            var totalRows = (count + profile.VisibleColumns - 1) / profile.VisibleColumns;
            var maxTop = Math.Max(1, totalRows - profile.VisibleRows + 1);
            var grid = ProfileRectangleOrFallback(window, profile, "listGridRect", BuildListGridFallback(window, profile, 4, 9));
            var rows = BuildVisualRowSignatureRects(grid, 4);
            var panel = window.ToScreenRectangle(profile.Rectangle("detailPanel"));
            if (panel.Size != new Size(450, 517)) throw new InvalidDataException("mark_geometry_unsupported");
            var equippedBadge = new Rectangle(panel.X + 66, panel.Y + 66, 25, 25);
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
                        throw new InvalidDataException("mark_position_uncertain");
                    guard.BindVerifiedPosition(++top);
                    visited++;
                    Save("applying");
                }
                Guard();
                if (top != targetTop) throw new InvalidDataException("mark_position_uncertain");
                var anchor = window.ToScreenPoint(new PointF(offset.X + step.X * column,
                    offset.Y + step.Y * visualRow));
                var point = DriveDiscSelectionGeometry.Center(anchor, client, profile);
                var card = SelectionProbeRect(window, point, profile);
                void Park() => window.MoveCursor(new Point(client.X + 938, client.Y + 102));
                window.LeftClick(point, 70);
                Park();
                string? Read()
                {
                    Guard();
                    using var badge = window.CaptureFrame(equippedBadge);
                    if (!Unoccupied(badge)) return null;
                    return DiscGameMarkProbe.Read(window, card);
                }
                var applied = await AddMarkOnceAsync(target.Desired, Read, () =>
                {
                    Guard();
                    window.LeftClick(new Point(client.X + (target.Desired == "locked" ? 1529 : 1447), client.Y + 834), 70);
                    Park();
                }, ms => Task.Delay(ms, token));
                if (applied)
                {
                    if (target.Desired == "locked") locked++;
                    else discarded++;
                }
                visited++;
                Save("applying");
            }
            Save("done");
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

    internal static async Task<bool> AddMarkOnceAsync(string desired, Func<string?> read, Action click, Func<int, Task> wait)
    {
        if (desired is not ("locked" or "discarded")) return false;

        // Only poll while the selection or toggle is settling. After the first
        // matching frame a second, independent frame must agree, without retry.
        async Task<bool> StableAsync(string expected, bool afterClick)
        {
            await wait(100);
            for (var attempt = 0; attempt < 17; attempt++)
            {
                var state = read();
                if (state == expected)
                {
                    await wait(80);
                    return read() == expected;
                }
                if (state != "unknown" && !(afterClick && state == "clear")) return false;
                if (attempt < 16) await wait(50);
            }
            return false;
        }

        if (!await StableAsync("clear", false)) return false;
        click();
        if (!await StableAsync(desired, true)) throw new InvalidDataException("mark_readback_uncertain");
        return true;
    }

    // A small portrait beside the slot number indicates equipment. No item
    // details, stat text or previous panel images are needed after positioning.
    private static bool Unoccupied(CapturedFrame badge)
    {
        for (var y = 0; y < 25; y += 2)
        for (var x = 0; x < 25; x += 2)
        {
            var pixel = badge.GetPixel(x, y);
            if (Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) > 60) return false;
        }
        return true;
    }
}
