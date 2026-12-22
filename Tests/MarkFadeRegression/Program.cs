using ZZZScannerNext.Scanning;

var tests = new (string Name, Func<Task> Run)[]
{
    ("fade wait completes before OCR baseline and click", FadeWaitPrecedesBaselineAndClick),
    ("unstable render aborts without OCR or click", UnstableRenderAborts),
    ("final readback still rejects an unconfirmed toggle", FinalReadbackStillRequired),
    ("hook is not reused for post-click readback", HookRunsOnceBeforeClick),
    ("unanchored release proof allows delayed settling without weakening agreement", ReleaseProofAllowsBoundedSettle),
    ("release proof refuses alternating rows and keeps anchored/cloud budgets", ReleaseProofRejectsContradiction),
    ("bulk displacement accepts only a clear whole-row thumb movement", BulkRowsAcceptClearWholeRow),
    ("bulk displacement rejects ambiguous, backward or over-budget travel", BulkRowsRejectUnsafeTravel),
    ("fast upward reset uses larger paced pulses and confirms at the clamped top", FastUpwardResetConfirmsTop),
    ("fast upward reset covers libraries beyond the old 1024-tick ceiling", FastUpwardResetCoversDeepLibrary),
    ("mark identity is bound to the exact planned position, never merely a desired set", MarkIdentityRequiresExactPosition),
};

var failed = 0;
foreach (var (name, run) in tests)
{
    try
    {
        await run();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {name}: {ex.Message}");
    }
}
Console.WriteLine($"RESULT passed={tests.Length - failed} failed={failed}");
return failed == 0 ? 0 : 1;

static async Task FadeWaitPrecedesBaselineAndClick()
{
    var order = new List<string>();
    var stable = false;
    var baselineReady = false;
    var clicked = false;
    string? Read() => !clicked ? "clear" : "discarded";
    string Resolve()
    {
        Assert(stable, "OCR baseline was captured before render stability");
        Assert(!clicked, "baseline was captured after the toggle click");
        baselineReady = true;
        order.Add("resolve");
        return "discarded";
    }
    void Click(string desired)
    {
        Assert(stable && baselineReady && desired == "discarded", "click was not gated by the settled baseline");
        clicked = true;
        order.Add("click");
    }
    async Task<bool> WaitForRenderStable()
    {
        order.Add("stable-wait-start");
        await Task.Delay(20);
        stable = true;
        order.Add("stable-wait-complete");
        return true;
    }

    var result = await ScanController.ApplySelectedMarkAsync(
        Read, Resolve, Click, _ => Task.CompletedTask, false, WaitForRenderStable);

    Assert(result == "discarded", "unexpected applied state");
    Assert(clicked, "toggle was not clicked");
    Assert(string.Join(",", order) == "stable-wait-start,stable-wait-complete,resolve,click", $"unexpected order {string.Join(",", order)}");
}

static async Task UnstableRenderAborts()
{
    var resolveCalls = 0;
    var clickCalls = 0;
    string? Read() => "clear";
    string Resolve() { resolveCalls++; return "locked"; }
    void Click(string desired) => clickCalls++;
    async Task<bool> WaitForRenderStable() { await Task.Yield(); return false; }

    try
    {
        await ScanController.ApplySelectedMarkAsync(
            Read, Resolve, Click, _ => Task.CompletedTask, false, WaitForRenderStable);
        throw new Exception("expected mark_panel_changed");
    }
    catch (InvalidDataException ex) when (ex.Message == "mark_panel_changed")
    {
    }
    Assert(resolveCalls == 0, "OCR baseline should not be captured");
    Assert(clickCalls == 0, "no toggle may be clicked while the panel is still changing");
}

static async Task FinalReadbackStillRequired()
{
    var readCount = 0;
    var clickCalls = 0;
    string? Read() => ++readCount <= 2 ? "clear" : "unknown";
    // First two reads are the pre-click clear confirmation. After the click,
    // every readback is unknown, so the toggle must be reported uncertain.
    async Task<bool> WaitForRenderStable() { await Task.Delay(5); return true; }
    void Click(string desired) => clickCalls++;

    try
    {
        await ScanController.ApplySelectedMarkAsync(
            Read, () => "locked", Click, _ => Task.CompletedTask, false, WaitForRenderStable);
        throw new Exception("expected mark_readback_uncertain");
    }
    catch (InvalidDataException ex) when (ex.Message == "mark_readback_uncertain")
    {
    }
    Assert(clickCalls == 1, "toggle should be attempted exactly once");
}

static async Task HookRunsOnceBeforeClick()
{
    var hookCalls = 0;
    var clicked = false;
    string? Read() => clicked ? "locked" : "clear";
    async Task<bool> WaitForRenderStable()
    {
        hookCalls++;
        Assert(!clicked, "hook should only protect the pre-click baseline");
        await Task.Delay(5);
        return true;
    }

    var result = await ScanController.ApplySelectedMarkAsync(
        Read, () => "locked", _ => clicked = true, _ => Task.CompletedTask, false, WaitForRenderStable);

    Assert(result == "locked", "unexpected applied state");
    Assert(hookCalls == 1, $"render hook should run once, ran {hookCalls} times");
}

static async Task ReleaseProofAllowsBoundedSettle()
{
    await Task.CompletedTask;
    var proof = new RowReleaseProof(null, false, 5.227);
    Assert(proof.Limit == 24, $"unanchored local proof should allow a bounded 24 samples, got {proof.Limit}");
    Assert(proof.Delay(15, 6) == 15 && proof.Delay(15, 7) == 30, "delay should stay gentle for a bounded settle");
    Assert(ScanController.BulkAdvanceDetentIntervalMilliseconds >= 80,
        "bulk wheel detents must be paced so the game does not drop them");
    Assert(ScanController.BulkAdvanceStableFrames == 3 && ScanController.BulkAdvanceMaxResidualRows <= 0.35,
        "bulk acceptance must keep its stability and whole-row requirements");
    for (var i = 0; i < 10; i++)
    {
        proof.Observe(Moving(RowAdvanceDecision.Ambiguous, 50), Moving(RowAdvanceDecision.Ambiguous, 50), Moving(RowAdvanceDecision.Ambiguous, 50),
            null, SelectionAnchorVerdict.None, 6, 50, 50);
        Assert(!proof.Confirmed && proof.Cause == "grid_moving", "a moving grid must not confirm");
    }
    proof.Observe(Moving(RowAdvanceDecision.OneRow, 2), Moving(RowAdvanceDecision.OneRow, 2), Moving(RowAdvanceDecision.OneRow, 2),
        null, SelectionAnchorVerdict.None, 5, 2, 2);
    Assert(!proof.Confirmed, "one stable frame must not confirm");
    proof.Observe(Moving(RowAdvanceDecision.OneRow, 0), Moving(RowAdvanceDecision.OneRow, 0), Moving(RowAdvanceDecision.OneRow, 0),
        null, SelectionAnchorVerdict.None, 5, 0, 0);
    Assert(proof.Confirmed && proof.Frames == 12 && proof.BestStreak == 2,
        $"two consecutive stable one-row observations should confirm, frames={proof.Frames}, streak={proof.BestStreak}");
}

static async Task ReleaseProofRejectsContradiction()
{
    await Task.CompletedTask;
    var proof = new RowReleaseProof(null, false, 5.227);
    for (var i = 0; i < 24; i++)
    {
        var decision = i % 2 == 0 ? RowAdvanceDecision.OneRow : RowAdvanceDecision.TwoRows;
        proof.Observe(Moving(decision, 0), Moving(decision, 0), Moving(decision, 0),
            null, SelectionAnchorVerdict.None, 5, 0, 0);
    }
    Assert(!proof.Confirmed, "alternating one-row/two-row decisions must never confirm");
    Assert(new RowReleaseProof(null, false, 5.227).Limit == 24, "local unanchored budget changed unexpectedly");
    Assert(new RowReleaseProof(null, true, 5.227).Limit == ScrollCell.ReleaseLimit, "cloud budget must remain unchanged");
    Assert(new RowReleaseProof(new ScrollCell { Row = 2, Column = 1 }, false, 5.227).Limit == ScrollCell.ReleaseLimit,
        "anchored local budget must remain unchanged");
}

static async Task BulkRowsAcceptClearWholeRow()
{
    await Task.CompletedTask;
    var before = new ScanController.ScrollbarThumbProbe(true, 318, 339, 0, 328);
    foreach (var (afterCenter, requested, expected) in new[] { (333, 1, 1), (370, 8, 8), (391, 12, 12), (412, 16, 16) })
    {
        var after = before with { StartY = before.StartY + afterCenter - before.CenterY,
            EndY = before.EndY + afterCenter - before.CenterY, CenterY = afterCenter };
        Assert(ScanController.TryEstimateBulkRowsAdvanced(before, after, 5.227, requested,
            out var rows, out _, out _), $"clear movement {afterCenter - before.CenterY}px should be accepted");
        Assert(rows == expected, $"pixel travel should map to {expected} rows, got {rows}");
    }
}

static async Task BulkRowsRejectUnsafeTravel()
{
    await Task.CompletedTask;
    var before = new ScanController.ScrollbarThumbProbe(true, 318, 339, 0, 328);
    ScanController.ScrollbarThumbProbe At(int center, int heightDelta = 0) =>
        before with { StartY = before.StartY + center - before.CenterY, EndY = before.EndY + center - before.CenterY + heightDelta, CenterY = center };
    Assert(!ScanController.TryEstimateBulkRowsAdvanced(before, At(328), 5.227, 8, out _, out _, out _),
        "no movement must be rejected");
    Assert(!ScanController.TryEstimateBulkRowsAdvanced(before, At(320), 5.227, 8, out _, out _, out _),
        "backward movement must be rejected");
    Assert(!ScanController.TryEstimateBulkRowsAdvanced(before, At(379), 5.227, 8, out _, out _, out _),
        "ambiguous fractional displacement (~9.76 rows) must be rejected");
    Assert(!ScanController.TryEstimateBulkRowsAdvanced(before, At(391), 5.227, 8, out _, out _, out _),
        "travel beyond requested batch must be rejected rather than clamped");
    Assert(!ScanController.TryEstimateBulkRowsAdvanced(before, At(370, 3), 5.227, 8, out _, out _, out _),
        "a changing thumb height must be rejected");
    Assert(!ScanController.TryEstimateBulkRowsAdvanced(default, At(370), 5.227, 8, out _, out _, out _),
        "missing before-thumb must be rejected");
    Assert(!ScanController.TryEstimateBulkRowsAdvanced(before, default, 5.227, 8, out _, out _, out _),
        "missing after-thumb must be rejected");
}

static async Task FastUpwardResetConfirmsTop()
{
    Assert(ScrollTopResetCoordinator.WheelBatchSize == 48
        && ScrollTopResetCoordinator.MaximumWheelTicks == 2048
        && ScrollTopResetCoordinator.RecoveryWheelDelayMilliseconds == 15,
        "fast upward reset constants changed unexpectedly");
    var mock = new FakeUpwardReset(startPosition: 300);
    var result = await mock.RunAsync();
    Assert(result.Confirmed && result.Phase == "wheel",
        $"top must be confirmed after reaching clamped position, phase={result.Phase}");
    Assert(result.WheelTicks == 336,
        $"300 remaining rows at one unit per notch need seven 48-notch pulses, got {result.WheelTicks}");
    Assert(mock.Position == 0, "overshooting wheel pulses must clamp at the true top, not skip rows");
    Assert(result.ElapsedMilliseconds == 6360,
        $"simulated reset should avoid old per-12 probing overhead, got {result.ElapsedMilliseconds}ms");
}

static async Task FastUpwardResetCoversDeepLibrary()
{
    var mock = new FakeUpwardReset(startPosition: 1500);
    var result = await mock.RunAsync();
    Assert(result.Confirmed && result.WheelTicks == 1536 && mock.Position == 0,
        $"deep list should reach clamped top within widened bound, ticks={result.WheelTicks}, phase={result.Phase}");
    Assert(result.WheelTicks > 1024, "deep-library case must exercise beyond the former 1024-tick ceiling");
    Assert(result.ElapsedMilliseconds < ScrollTopResetCoordinator.MaximumResetMilliseconds,
        "deep reset must finish within the existing hard deadline");
}

static async Task MarkIdentityRequiresExactPosition()
{
    await Task.CompletedTask;
    var first = new string('a', 64);
    var expected = new string('b', 64);
    var otherDesired = new string('c', 64);
    var plan = new Soda.DiscMarks.DiscMarkPlan(
        "00000000-0000-0000-0000-000000000001", new string('0', 64),
        new HashSet<string>(), new HashSet<string> { expected, otherDesired },
        new[] { first, expected, otherDesired }, 3);
    var seen = new HashSet<string>();
    Assert(ScanController.ResolveSelectedMark(plan, 1, expected, seen) == "discarded",
        "the exact planned identity must still be accepted");
    Assert(ScanController.ResolveSelectedMark(plan, 2, otherDesired, seen) == "discarded",
        "another exact planned identity must still be accepted");
    try
    {
        ScanController.ResolveSelectedMark(plan, 1, otherDesired, new HashSet<string>());
        throw new Exception("identity at a different desired position must be rejected");
    }
    catch (InvalidDataException ex) when (ex.Message == "mark_position_uncertain")
    {
    }
    try
    {
        ScanController.ResolveSelectedMark(plan, 2, expected, new HashSet<string>());
        throw new Exception("already seen identity must be rejected at a second position");
    }
    catch (InvalidDataException ex) when (ex.Message == "mark_position_uncertain")
    {
    }
    try
    {
        ScanController.ResolveSelectedMark(plan, 0, first, new HashSet<string>());
        throw new Exception("an unrelated identity must be rejected even if the position exists");
    }
    catch (InvalidDataException ex) when (ex.Message == "mark_position_uncertain")
    {
    }
    Assert(seen.Count == 2, "only accepted exact matches may be remembered as seen");
}

static RowAdvanceEvidence Moving(RowAdvanceDecision decision, int frameDistance)
{
    var strong = frameDistance <= RowScrollCoordinator.StableFrameTolerance;
    return new RowAdvanceEvidence(decision, decision == RowAdvanceDecision.TwoRows ? 2 : 1, 20, 30, 10, strong,
        60, 20, decision == RowAdvanceDecision.TwoRows ? 20 : 40, 30, strong ? "scrollbar_1_row_position_confirmed" : "insufficient_stable_confirmation");
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

sealed class FakeUpwardReset(int startPosition)
{
    public int Position { get; private set; } = startPosition;
    private long clock;

    public Task<ScrollTopResetResult> RunAsync() => ScrollTopResetCoordinator.RunAsync(
        ScrollTopResetCoordinator.MaximumWheelTicks,
        ScrollTopResetCoordinator.RecoveryWheelDelayMilliseconds,
        20,
        System.Drawing.Color.FromArgb(128, 128, 128),
        26,
        () => Position == 0 ? System.Drawing.Color.FromArgb(128, 128, 128) : System.Drawing.Color.Black,
        () => Position = Math.Max(0, Position - 1),
        () => { },
        null,
        CancellationToken.None,
        (milliseconds, _) => { clock += milliseconds; return Task.CompletedTask; },
        () => Position == 0,
        resetBeforeProbe: false,
        monotonicElapsedMilliseconds: () => clock,
        observedThumbStart: () => Position);
}
