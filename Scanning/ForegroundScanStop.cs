namespace ZZZScannerNext.Scanning;

// Owned by one ordinary scan. The timer covers waits between inputs, while
// CheckBeforeInput covers a key press during an expensive visual guard.
internal sealed class ForegroundScanStop : IAsyncDisposable
{
    private readonly Func<bool> _targetForeground;
    private readonly Func<short> _escapeState;
    private readonly CancellationTokenSource _scan;
    private readonly PeriodicTimer _timer = new(TimeSpan.FromMilliseconds(16));
    private readonly Task _watch;
    private int _requested;

    private ForegroundScanStop(Func<bool> targetForeground, Func<short> escapeState, CancellationTokenSource scan)
    {
        _targetForeground = targetForeground;
        _escapeState = escapeState;
        _scan = scan;
        _watch = WatchAsync();
    }

    internal static ForegroundScanStop? Start(bool marking, Func<bool> targetForeground,
        Func<short> escapeState, CancellationTokenSource scan) =>
        marking ? null : new ForegroundScanStop(targetForeground, escapeState, scan);

    internal bool Requested => Volatile.Read(ref _requested) != 0;

    private void Poll()
    {
        // Ignore the unreliable "pressed since last call" bit. An Esc used
        // outside the bound game window must not carry over to this scan.
        if (Requested || _scan.IsCancellationRequested || !_targetForeground() ||
            (_escapeState() & 0x8000) == 0 || !_targetForeground() || _scan.IsCancellationRequested) return;
        if (Interlocked.CompareExchange(ref _requested, 1, 0) == 0) _scan.Cancel();
    }

    internal void CheckBeforeInput()
    {
        Poll();
        if (Requested) throw new OperationCanceledException(_scan.Token);
        _scan.Token.ThrowIfCancellationRequested();
    }

    private async Task WatchAsync()
    {
        try
        {
            while (await _timer.WaitForNextTickAsync(_scan.Token).ConfigureAwait(false))
                Poll();
        }
        catch (OperationCanceledException) when (_scan.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        _timer.Dispose();
        await _watch.ConfigureAwait(false);
    }
}

// Keep cancellation distinct from an incomplete export. The CLI needs this
// exact run's directory even if Esc was pressed before the first capture.
internal sealed class ForegroundScanStoppedException(string outputDirectory, int visited, int queued, int completed, int failed)
    : OperationCanceledException("scan_escape")
{
    internal ScanRunResult Result { get; } = new()
    {
        OutputDirectory = outputDirectory, Success = false, Status = "canceled", ErrorCode = "scan_escape",
        Visited = visited, Queued = queued, Completed = completed, Failed = failed
    };
}
