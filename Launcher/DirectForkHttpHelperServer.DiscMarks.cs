using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZZZScannerHelper;

internal static partial class Program
{
    private sealed partial class DirectForkHttpHelperServer
    {
        private sealed record MarkRequest(DiscMarkPlan Plan, byte[] Body);
        private string? _markRoot;

        private async Task StartMarksAsync(HttpListenerContext context, CancellationToken token)
        {
            var request = context.Request;
            MarkRequest marks;
            try
            {
                if (request.ContentLength64 is < 1 or > DiscMarkPlan.Limit ||
                    string.IsNullOrWhiteSpace(request.Headers["Origin"]) ||
                    request.ContentType?.Split(';')[0].Trim() != "application/json")
                    throw new InvalidDataException();
                var bytes = new byte[(int)request.ContentLength64];
                await request.InputStream.ReadExactlyAsync(bytes, token);
                marks = new(DiscMarkPlan.Parse(bytes), bytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await JsonAsync(context.Response, 400, new JsonObject { ["error"] = "invalid_mark_request" }, token);
                return;
            }
            await _initialization.WaitAsync(token);
            if (_jobs.IsBusy || Snapshot()["discMarks"]?["id"]?.GetValue<string>() == marks.Plan.Id)
            {
                await JsonAsync(context.Response, 409, new JsonObject { ["error"] = "scanner_busy" }, token);
                return;
            }
            StartDirectFork(request.Headers["X-Soda-Scanner-Token"]!, 0, marks);
            await NodeAsync(context.Response, 202, Snapshot(), token);
        }

        // Publish only the bounded receipt for this job. No image, hash or account
        // data is exposed. Do not promote the pre-mark scan to an import result.
        private void ReadMarkReceipt(long job, string root, DiscMarkPlan plan, bool finished = false)
        {
            var file = DirectForkTaskOutput.FileFor(root, "disc-mark-result.json");
            if (file is null && !finished) return;
            if (file is null || new FileInfo(file).Length > 1024) throw new InvalidDataException("mark_receipt_missing");
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var receipt = document.RootElement;
            var phase = receipt.GetProperty("phase").GetString();
            var locked = receipt.GetProperty("locked").GetInt32();
            var discarded = receipt.GetProperty("discarded").GetInt32();
            var visited = receipt.GetProperty("visited").GetInt32();
            if (receipt.GetProperty("id").GetString() != plan.Id ||
                phase is not ("matching" or "applying" or "stopped" or "changed" or "done") ||
                locked < 0 || locked > plan.Lock.Count || discarded < 0 || discarded > plan.Discard.Count ||
                visited < 0 || finished && phase is not ("changed" or "done"))
                throw new InvalidDataException("mark_receipt_invalid");
            _jobs.Publish(job, () =>
            {
                _snapshot["discMarks"] = plan.Receipt(!finished && phase == "done" ? "applying" : phase, locked, discarded, visited);
                if (phase == "applying" && receipt.TryGetProperty("topRow", out var row) &&
                    row.ValueKind == JsonValueKind.Number && row.TryGetInt32(out var top) &&
                    top > 0 && top <= (plan.WarehouseCount + 8) / 9)
                    _snapshot["discMarks"]!["topRow"] = top;
                if (phase == "changed" && receipt.TryGetProperty("issue", out var issue) &&
                    issue.ValueKind == JsonValueKind.String && issue.GetString() is
                    "outline_missing" or
                    "outline_multiple" or
                    "outline_displaced" or
                    "position_conflict" or
                    "grid_moving" or
                    "position_unclear" or
                    "incomplete" or
                    "row_uncertain" or
                    "identity_uncertain" or "inventory_changed" or "order_mismatch" or "panel_unstable" or
                    "readback_uncertain" or
                    "panel_changed")
                    _snapshot["discMarks"]!["issue"] = issue.GetString();
                if (!finished) return;
                _markRoot = null;
                _snapshot["state"] = _resultPath is null ? "ready" : "completed";
                _snapshot["progress"] = null;
                _snapshot["error"] = null;
                Publish();
            });
        }
    }
}
