using System.Drawing;
using ZZZScannerNext.Interop;

namespace ZZZScannerNext.Scanning;

public sealed class GameWindow : IDisposable
{
    private readonly IntPtr _handle;
    private readonly IntPtr _contentHandle;
    private readonly GameWindowTarget _target;
    private readonly CaptureSourceCoordinator _captureSource = new(new GdiCaptureSource());
    private Action? _inputGuard;
    private Action? _scanStopGuard;
    private Action? _traversalPositionGuard;
    private bool _captureContextBound;
    private Rectangle _clientScreenRect;
    private float _coordinateScale = 1f;
    private bool _disposed;

    private GameWindow(GameWindowTarget target, ClientMetrics metrics)
    {
        _handle = target.Handle;
        _contentHandle = target.ContentHandle;
        _target = target;
        ProcessName = target.ProcessName;
        IsCloud = target.IsCloud;
        _clientScreenRect = metrics.ScreenRect;
        _coordinateScale = metrics.Scale;
        Dpi = NativeMethods.TryGetDpiForWindow(_handle);
    }

    public Rectangle ClientScreenRect => _clientScreenRect;
    public int Dpi { get; private set; }
    public float CoordinateScale => _coordinateScale;
    public string ActiveCaptureMode => _captureSource.Name;
    public string ActiveFrameBackend => _captureSource.FrameBackendName;
    public string ProcessName { get; }
    public bool IsCloud { get; }
    internal string WindowMode => GameWindowMode.Read(_target);
    internal Point? LastSelectionClick { get; private set; }
    internal Point? LastPointerPosition { get; private set; }

    public static GameWindow Find(string processName)
    {
        NativeMethods.TryEnablePerMonitorDpiAwareness();
        var target = GameWindowDiscovery.Find(processName);
        EnsureCurrentProcessCanAccess(target.ProcessId, target.ProcessName);
        return new GameWindow(target, GetClientMetrics(target.ContentHandle));
    }

    public static void EnsureCurrentProcessCanAccess(string processName)
    {
        NativeMethods.TryEnablePerMonitorDpiAwareness();
        var target = GameWindowDiscovery.Find(processName);
        EnsureCurrentProcessCanAccess(target.ProcessId, target.ProcessName);
    }

    private static void EnsureCurrentProcessCanAccess(int processId, string processName)
    {
        if (NativeMethods.RequiresElevationForProcess(processId))
        {
            throw new ScannerElevationRequiredException(
                $"游戏进程 {processName} 的权限高于当前扫描器，普通权限无法可靠截图或发送输入。");
        }
    }

    public void BringToFront()
    {
        if (!GameWindowDiscovery.IsCurrent(_target, requireUniqueRenderer: true))
            throw new ScannerFailureException("game_window_not_visible", "游戏窗口已变化",
                "原游戏画面已关闭或切换，已停止扫描。", "请重新打开驱动仓库后再扫描。");
        var restoring = NativeMethods.IsIconic(_handle);
        if (!NativeMethods.TryActivateForegroundWindow(_handle))
        {
            throw new ScannerFailureException("game_window_not_foreground", "游戏未切到前台",
                "已找到游戏，但未能切到前台。本次未点击或滚动。",
                "请先打开驱动仓库并保持游戏窗口可见，再重新扫描。",
                !restoring && GameWindowDiscovery.IsCurrent(_target, requireUniqueRenderer: true)
                    ? ScanWindowObservation.From(this).Fields : null);
        }

        // A minimized cloud game can regain focus before its render child
        // has a non-empty client. Wait only for that same bound renderer.
        var restored = ReadCaptureContext(requireUniqueRenderer: true);
        for (var attempt = 0; AwaitingRestoredClient(restoring, attempt, restored); attempt++)
        {
            Thread.Sleep(25);
            restored = ReadCaptureContext(requireUniqueRenderer: true);
        }
        if (!restored.Visible || !restored.Foreground || restored.Client.Width <= 0 || restored.Client.Height <= 0)
            WindowCaptureContextPolicy.EnsureCurrent(_clientScreenRect, Dpi, restored);
        _clientScreenRect = restored.Client;
        Dpi = restored.Dpi;
        EnsureCaptureContextCurrent(requireUniqueRenderer: true);
    }

    internal static bool AwaitingRestoredClient(bool restoring, int attempt, WindowCaptureContext observed) =>
        restoring && attempt < 20 && observed.Visible && observed.Foreground &&
        (observed.Client.Width <= 0 || observed.Client.Height <= 0);

    public void ConfigureCaptureMode(CaptureMode mode, Action<string>? log = null)
    {
        _captureSource.ConfigureLog(log);
        if (mode == CaptureMode.Gdi)
        {
            SwitchCaptureSource(new GdiCaptureSource());
            log?.Invoke($"Capture backend active: gdi. captureFrameBackend={_captureSource.FrameBackendName}");
            return;
        }

        try
        {
            var framePolicy = DxgiFrameBackendPolicy.Current;
            SwitchCaptureSource(DxgiDesktopCaptureSource.Create(_clientScreenRect));
            log?.Invoke($"Capture backend active: dxgi. client={_clientScreenRect}, dxgiFramePolicy={framePolicy.Name}, captureFrameBackend={_captureSource.FrameBackendName}");
        }
        catch (Exception ex)
        {
            var framePolicy = DxgiFrameBackendPolicy.Current;
            SwitchCaptureSource(new GdiCaptureSource());
            log?.Invoke($"Capture backend fallback: requested=dxgi, active=gdi, dxgiFramePolicy={framePolicy.Name}, captureFrameBackend={_captureSource.FrameBackendName}, reason={ex.GetType().Name}: {ex.Message}");
        }
    }

    public void LeftClick(Point point, int durationMs = 0)
    {
        EnsureInputAllowed();
        SetPointerPosition(point);
        SendLeftClick(durationMs);
        LastSelectionClick = LastPointerPosition;
    }

    // Parking the cursor and toggling the selected disc do not select a
    // different card. A wheel or drag invalidates the previous grid position.
    internal void ClickDiscMark(DiscMarkGeometry geometry, string desired)
    {
        EnsureInputAllowed();
        SetPointerPosition(geometry.Toggle(desired));
        SendLeftClick(70);
    }

    public void LeftClickCurrent(int durationMs = 0)
    {
        EnsureInputAllowed();
        SendLeftClick(durationMs);
        LastSelectionClick = LastPointerPosition;
    }

    private void SendLeftClick(int durationMs)
    {
        EnsureInputTarget();
        NativeMethods.mouse_event(NativeMethods.MouseEventLeftDown, 0, 0, 0, UIntPtr.Zero);
        if (durationMs > 0)
        {
            Thread.Sleep(durationMs);
        }

        NativeMethods.mouse_event(NativeMethods.MouseEventLeftUp, 0, 0, 0, UIntPtr.Zero);
    }

    public void MouseWheel(int delta)
    {
        EnsureInputAllowed();
        LastSelectionClick = null;
        EnsureInputTarget();
        NativeMethods.mouse_event(NativeMethods.MouseEventWheel, 0, 0, delta, UIntPtr.Zero);
    }

    public void LeftDrag(Point start, Point end, int durationMs = 120)
    {
        EnsureInputAllowed();
        LastSelectionClick = null;
        SetPointerPosition(start);
        EnsureInputTarget();
        NativeMethods.mouse_event(NativeMethods.MouseEventLeftDown, 0, 0, 0, UIntPtr.Zero);
        try
        {
            var steps = Math.Max(4, durationMs / 16);
            for (var i = 1; i <= steps; i++)
            {
                var x = start.X + (end.X - start.X) * i / steps;
                var y = start.Y + (end.Y - start.Y) * i / steps;
                SetPointerPosition(new Point(x, y));
                Thread.Sleep(Math.Max(1, durationMs / steps));
            }
        }
        finally
        {
            NativeMethods.mouse_event(NativeMethods.MouseEventLeftUp, 0, 0, 0, UIntPtr.Zero);
        }
    }

    public void MoveCursor(Point point)
    {
        SetPointerPosition(point);
    }

    private void SetPointerPosition(Point point)
    {
        // Track only this scan's own input, without sampling another app's pointer.
        LastPointerPosition = null;
        EnsureInputTarget();
        if (!NativeMethods.SetCursorPos(point.X, point.Y))
        {
            throw new ScannerFailureException(
                "input_position_failed",
                "无法定位扫描指针",
                "鼠标未能移动到目标位置，已停止扫描。",
                "请保持游戏可见且位于前台，然后重新扫描。");
        }

        LastPointerPosition = point;
    }

    public Bitmap Capture(Rectangle screenRect)
    {
        VerifyBoundCaptureContext();
        return _captureSource.Capture(screenRect);
    }

    internal CapturedFrame CaptureFrame(Rectangle screenRect)
    {
        VerifyBoundCaptureContext();
        return _captureSource.CaptureFrame(screenRect);
    }

    internal bool TryCapture(Rectangle screenRect, out Bitmap? image)
    {
        VerifyBoundCaptureContext();
        return _captureSource.TryCapture(screenRect, out image);
    }

    public Color GetPixel(Point point)
    {
        VerifyBoundCaptureContext();
        return _captureSource.GetPixel(point);
    }

    public Point ToScreenPoint(PointF normalized, bool clientToScreen = true)
    {
        return MapToScreenPoint(_clientScreenRect, normalized, Dpi, clientToScreen);
    }

    internal void ConfigureInputGuard(Action? inputGuard)
    {
        _inputGuard = inputGuard;
    }

    internal void ConfigureTraversalPositionGuard(Action? guard) => _traversalPositionGuard = guard;

    internal void ConfigureScanStopGuard(Action guard) => _scanStopGuard = guard;

    internal bool IsTargetForeground() => GameWindowDiscovery.IsForeground(_target);

    internal bool IsCaptureContextCurrent() =>
        WindowCaptureContextPolicy.Failure(_clientScreenRect, Dpi, ReadCaptureContext()) is null;

    internal void BindCaptureContext()
    {
        EnsureCaptureContextCurrent(requireUniqueRenderer: true);
        _captureContextBound = true;
    }

    private WindowCaptureContext ReadCaptureContext(bool requireUniqueRenderer = false)
    {
        var visible = GameWindowDiscovery.IsCurrent(_target, requireUniqueRenderer)
            && NativeMethods.IsWindowVisible(_handle) && !NativeMethods.IsIconic(_handle)
            && NativeMethods.IsWindowVisible(_contentHandle);
        if (!visible) return new(Rectangle.Empty, Dpi, false, false);
        try
        {
            return new(GetClientMetrics(_contentHandle).ScreenRect, NativeMethods.TryGetDpiForWindow(_handle),
                true, GameWindowDiscovery.IsForeground(_target));
        }
        catch (InvalidOperationException)
        {
            return new(Rectangle.Empty, Dpi, false, false);
        }
    }

    private void EnsureCaptureContextCurrent(bool requireUniqueRenderer = false) =>
        WindowCaptureContextPolicy.EnsureCurrent(_clientScreenRect, Dpi, ReadCaptureContext(requireUniqueRenderer));

    private void VerifyBoundCaptureContext()
    {
        if (_captureContextBound) EnsureCaptureContextCurrent();
    }

    internal void VerifyTraversalPosition() => _traversalPositionGuard?.Invoke();

    private void EnsureInputAllowed()
    {
        _scanStopGuard?.Invoke();
        EnsureCaptureContextCurrent();
        _inputGuard?.Invoke();
        VerifyTraversalPosition();
    }

    // A visual guard, pointer movement or the game itself may change focus.
    // Recheck the original root and sole renderer at each actual input site.
    private void EnsureInputTarget()
    {
        EnsureCaptureContextCurrent(requireUniqueRenderer: true);
        _scanStopGuard?.Invoke();
    }

    internal static Point MapToScreenPoint(
        Rectangle clientScreenRect,
        PointF normalized,
        int dpi,
        bool clientToScreen = true)
    {
        _ = dpi;
        var x = (int)Math.Round(normalized.X * clientScreenRect.Width);
        var y = (int)Math.Round(normalized.Y * clientScreenRect.Height);
        return clientToScreen ? new Point(clientScreenRect.X + x, clientScreenRect.Y + y) : new Point(x, y);
    }

    public Rectangle ToScreenRectangle(RectangleF normalized)
    {
        var x = (int)Math.Round(normalized.X * _clientScreenRect.Width);
        var y = (int)Math.Round(normalized.Y * _clientScreenRect.Height);
        var width = Math.Max(1, (int)Math.Round(normalized.Width * _clientScreenRect.Width));
        var height = Math.Max(1, (int)Math.Round(normalized.Height * _clientScreenRect.Height));
        return new Rectangle(_clientScreenRect.X + x, _clientScreenRect.Y + y, width, height);
    }

    public Size ToClientSize(SizeF normalized)
    {
        return new Size(
            Math.Max(1, (int)Math.Round(normalized.Width * _clientScreenRect.Width)),
            Math.Max(1, (int)Math.Round(normalized.Height * _clientScreenRect.Height)));
    }

    private static ClientMetrics GetClientMetrics(IntPtr handle)
    {
        var logicalClientScreen = GameWindowDiscovery.ReadClientRectangle(handle);
        // CopyFromScreen and SetCursorPos operate in the same coordinate space that
        // ClientToScreen returns for this process. Converting it again by DPI makes
        // high-DPI secondary monitors overshoot the lower rows.
        return new ClientMetrics(logicalClientScreen, 1f);
    }

    private void SwitchCaptureSource(IWindowCaptureSource captureSource)
    {
        _captureSource.Replace(captureSource);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _captureSource.Dispose();
    }

    private readonly record struct ClientMetrics(Rectangle ScreenRect, float Scale);
}

public sealed class ScannerElevationRequiredException : InvalidOperationException, IScannerFailureException
{
    public ScannerElevationRequiredException(string message)
        : base(message)
    {
    }

    public string Code => "elevation_required";
    public string Title => "需要管理员权限";
    public string Remedy => "请以管理员权限重启扫描器；只有这一次启动会请求 UAC。";
    public bool Retryable => true;
    public IReadOnlyDictionary<string, object?> DiagnosticDetails { get; } =
        new Dictionary<string, object?>();
}
