using System.Diagnostics;
using System.Drawing;

namespace ZZZScannerNext.Scanning;

public sealed partial class ScanController
{
    private sealed class TraversalPositionGuard(GameWindow window, ScanProfile profile, ScanLog log, bool enabled, CancellationToken token) : IDisposable
    {
        private ScrollbarThumbProbe _expected;
        private int _visibleTop;
        private bool _bound;
        private WarehouseMonitorSignature? _headerBaseline;

        public void BindVerifiedPosition(int visibleTop, ScrollbarThumbProbe verified = default)
        {
            if (!enabled) return;
            // Preserve the accepted release position across the hand-off. A delayed
            // rebound must never become the reference for the following row.
            _expected = verified.Found ? verified : CaptureScrollbarThumbProbe(window, profile, includeThumbEnds: true);
            for (int sample = 0; !_expected.Found && sample < 5; sample++)
            {
                token.ThrowIfCancellationRequested();
                if (!window.IsCaptureContextCurrent()) break;
                if (token.WaitHandle.WaitOne(window.IsCloud ? 80 : 35)) token.ThrowIfCancellationRequested();
                _expected = CaptureScrollbarThumbProbe(window, profile, includeThumbEnds: true);
            }
            if (!_expected.Found) throw NavigationFailure("无法绑定扫描行的滚动条位置。",
                new Dictionary<string, object?> { ["phase"] = "traversal_position", ["reason"] = "scrollbar_position_missing", ["visibleTopLogicalRow"] = visibleTop, ["positionFound"] = false });
            if (_headerBaseline is null)
            {
                using var header = window.Capture(window.ToScreenRectangle(profile.Rectangle("inventoryCount")));
                _headerBaseline = WarehousePreflightEvaluator.CreateMonitorSignature(header,
                    [new Rectangle(Point.Empty, header.Size)]);
            }
            _visibleTop = visibleTop;
            _bound = true;
            if (verified.Found) Verify();
            window.ConfigureTraversalPositionGuard(Verify);
            log.WriteEvent("TRAVERSAL_POSITION_BOUND", $"visibleTopLogicalRow={_visibleTop}, thumb={_expected.StartY}-{_expected.EndY}");
        }

        public void Verify()
        {
            if (!enabled || !_bound) return;
            token.ThrowIfCancellationRequested();
            var actual = CaptureScrollbarThumbProbe(window, profile, includeThumbEnds: true);
            token.ThrowIfCancellationRequested();
            var failure = TraversalPositionPolicy.Failure(_expected, actual);
            if (failure is null) return;
            var samples = 0;
            if (actual.Found)
            {
                // One inconsistent frame is a reason to freeze input, never a new origin.
                var proof = TraversalPositionPolicy.RecheckDisplacement(_expected, actual,
                    CaptureRecoveryPosition, token, window.IsCloud ? 75 : 35);
                samples = proof.Samples;
                if (proof.Failure is null)
                {
                    log.WriteEvent("TRAVERSAL_REBOUND_RECOVERED", $"visibleTopLogicalRow={_visibleTop}, samples={samples}");
                    return;
                }
            }
            else
            {
                log.WriteEvent("TRAVERSAL_POSITION_WAIT", $"visibleTopLogicalRow={_visibleTop}, expectedThumb={_expected.StartY}-{_expected.EndY}, timeoutMs={TraversalPositionPolicy.MissingPositionTimeoutMilliseconds}, reason=scrollbar_position_missing");
                var confirmation = TraversalPositionPolicy.ConfirmAfterMissing(_expected,
                    CaptureRecoveryPosition, token);
                samples = confirmation.Samples;
                actual = confirmation.Actual;
                failure = confirmation.Failure;
                if (failure is null)
                {
                    log.WriteEvent("TRAVERSAL_POSITION_RECOVERED", $"visibleTopLogicalRow={_visibleTop}, expectedThumb={_expected.StartY}-{_expected.EndY}, actualThumb={actual.StartY}-{actual.EndY}, samples={confirmation.Samples}");
                    return;
                }
            }
            log.WriteEvent("TRAVERSAL_POSITION_LOST", $"visibleTopLogicalRow={_visibleTop}, expectedThumb={_expected.StartY}-{_expected.EndY}, actualThumb={actual.StartY}-{actual.EndY}, found={actual.Found}, reason={failure}");
            throw NavigationFailure(failure == "scrollbar_position_missing"
                ? "暂时无法确认列表位置，等待画面恢复后仍未确认，已停止扫描。"
                : "扫描一行期间列表位置发生变化，已停止，避免漏扫或重复导入。",
                new Dictionary<string, object?>
                {
                    ["phase"] = "traversal_position", ["reason"] = failure,
                    ["clientKind"] = window.IsCloud ? "cloud" : "local", ["probeSamples"] = samples,
                    ["visibleTopLogicalRow"] = _visibleTop, ["positionFound"] = actual.Found,
                    ["expectedThumbStart"] = _expected.StartY - window.ClientScreenRect.Top,
                    ["expectedThumbEnd"] = _expected.EndY - window.ClientScreenRect.Top,
                    ["actualThumbStart"] = actual.Found ? actual.StartY - window.ClientScreenRect.Top : null,
                    ["actualThumbEnd"] = actual.Found ? actual.EndY - window.ClientScreenRect.Top : null
                });
        }

        private ScrollbarThumbProbe CaptureRecoveryPosition()
        {
            if (!window.IsCaptureContextCurrent()) return default;
            var watch = Stopwatch.StartNew();
            var bounds = window.ClientScreenRect;
            using var frame = window.CaptureFrame(bounds);
            using var bitmap = frame.ToBitmap();
            var health = WarehousePreflightEvaluator.EvaluateCaptureHealth(bitmap);
            var header = window.ToScreenRectangle(profile.Rectangle("inventoryCount"));
            header.Offset(-bounds.Left, -bounds.Top);
            var headerScore = health.Passed && _headerBaseline is not null
                ? WarehousePreflightEvaluator.CompareMonitorSignature(_headerBaseline,
                    WarehousePreflightEvaluator.CreateMonitorSignature(bitmap, [header]))
                : 0;
            var minimumScore = Math.Clamp((profile.VisualProbes?.WarehousePreflight ?? new WarehousePreflightPolicy()).MonitorMinimumScore, 1, 100);
            var contextCurrent = window.IsCaptureContextCurrent();
            var track = ScrollbarProbeBounds(window, profile, true);
            var thumb = LocateScrollbarThumb(frame, bounds, track, profile.Color("scrollBar"),
                Math.Max(0, profile.ColorTolerance), null, ThumbSearchArea(track, bounds));
            log.WriteEvent("TRAVERSAL_POSITION_CAPTURE", $"elapsedMs={watch.Elapsed.TotalMilliseconds:F1}, backend={frame.BackendName}, contextCurrent={contextCurrent}, healthPassed={health.Passed}, headerScore={headerScore}, requiredScore={minimumScore}, found={thumb.Found}, thumb={thumb.StartY}-{thumb.EndY}");
            // A detected displacement is never hidden by a failed context check.
            if (thumb.Found && TraversalPositionPolicy.Failure(_expected, thumb) is not null) return thumb;
            return contextCurrent && health.Passed && headerScore >= minimumScore ? thumb : default;
        }

        public void SuspendForAdvance()
        {
            Verify();
            _bound = false;
            window.ConfigureTraversalPositionGuard(null);
        }

        public void Dispose() => window.ConfigureTraversalPositionGuard(null);
    }
}
