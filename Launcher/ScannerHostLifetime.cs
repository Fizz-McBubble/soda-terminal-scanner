using Soda.Installation;
using System.Text.Json.Nodes;

namespace ZZZScannerHelper;

// A recovered batch can be fetched before a new scan. Fetching its metadata
// does not transfer the batch, and an old response cannot release a new one.
internal sealed class ScannerHostLifetime(TimeProvider? clock = null)
{
    internal LoopbackLifetime Idle { get; } = new(clock);
    private readonly object result = new();
    private bool waitingForExit;

    internal void Start(string owner, bool marking)
    {
        lock (Idle.Gate)
        {
            Idle.Finish(owner);
            if (!marking) Idle.Finish(result);
            waitingForExit = true;
        }
    }

    internal bool Busy(bool initializing, bool reserved)
    {
        if (initializing || reserved) return true;
        if (waitingForExit)
        {
            waitingForExit = false;
            Idle.Finish(this);
        }
        return false;
    }

    internal void Ready() => Idle.Hold(result, LoopbackLifetime.AwaitingResult);
    internal void Offered() => Idle.Offer(result);

    // Manual calibration also includes duplicates whose raw state is "ready".
    internal static bool NeedsEvidence(string status, JsonArray items) =>
        status != "ready_for_review" || items.Any(item => item?["duplicate"] is JsonValue flag &&
            flag.TryGetValue<bool>(out var duplicate) && duplicate);

    internal void Delivered(string owner, bool review)
    {
        lock (Idle.Gate)
        {
            Idle.Finish(result);
            Idle.Finish(owner);
            if (review) Idle.Hold(owner, LoopbackLifetime.Reviewing);
        }
    }

    internal void Stop(string owner) => Delivered(owner, false);
}
