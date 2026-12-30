using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using ZZZScannerNext.Interop;

namespace ZZZScannerNext.Scanning;

internal readonly record struct GameWindowTarget(
    IntPtr Handle, IntPtr ContentHandle, int ProcessId, string ProcessName, bool IsCloud, bool Foreground);
internal readonly record struct GameWindowObservation(
    long Handle, long Parent, int ProcessId, string ProcessName, string Title, string Class,
    Rectangle Client, bool Visible, bool MainWindow = false, bool Minimized = false);

internal static class GameWindowDiscovery
{
    internal const string LocalProcessName = "ZenlessZoneZero";
    internal const string CloudProcessName = "Zenless Zone Zero Cloud";

    // The standard entry uses "auto". Explicit process overrides never
    // silently fall back to another app, including the local client's name.
    internal static string[] ProcessNames(string requested) =>
        requested.Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? [LocalProcessName, CloudProcessName, "ZenlessZoneZeroCloud"]
                : [Path.GetFileNameWithoutExtension(requested)];

    internal static bool IsCloudProcess(string name) =>
        name.Equals(CloudProcessName, StringComparison.OrdinalIgnoreCase)
            || name.Equals("ZenlessZoneZeroCloud", StringComparison.OrdinalIgnoreCase);

    internal static GameWindowTarget Find(string requested) => Select(Observe(requested), requested);

    internal static GameWindowTarget Select(IReadOnlyList<GameWindowTarget> candidates, string requested)
    {
        var names = ProcessNames(requested);
        var eligible = candidates.Where(candidate => names.Contains(candidate.ProcessName, StringComparer.OrdinalIgnoreCase)).ToArray();
        var foreground = eligible.Where(candidate => candidate.Foreground).ToArray();
        if (foreground.Length == 1) return foreground[0];
        if (eligible.Length == 1) return eligible[0];
        if (eligible.Length > 1) throw Ambiguous();
        throw new ScannerFailureException("game_process_not_found", "未找到游戏画面",
            "未找到游戏窗口进程（本机绝区零或云·绝区零）",
            "请进入本机绝区零或云·绝区零的驱动仓库；云绝启动器本身没有可扫描的游戏画面。");
    }

    private static ScannerFailureException Ambiguous() => new("game_window_ambiguous", "检测到多个游戏窗口",
        "检测到多个游戏画面，无法确定本次扫描对象。", "将要扫描的驱动仓库切到前台，再重新扫描。");

    internal static IReadOnlyList<GameWindowTarget> Observe(string requested)
    {
        var observed = Inspect(requested);
        var foreground = NativeMethods.GetForegroundWindow();
        var known = observed.Any(window => window.Handle == foreground.ToInt64());
        return ResolveCandidates(observed, foreground.ToInt64(), known ? NativeMethods.GetAncestor(foreground, 2).ToInt64() : 0,
            known ? NativeMethods.WindowProcessId(foreground) : 0);
    }

    internal static IReadOnlyList<GameWindowTarget> ResolveCandidates(
        IReadOnlyList<GameWindowObservation> observed, long foreground, long foregroundRoot, int foregroundProcessId)
    {
        var candidates = Candidates(observed, foreground, foregroundRoot, foregroundProcessId);
        // An ambiguous cloud surface must not silently promote a background
        // local client just because it was the only unambiguous candidate.
        if (!candidates.Any(candidate => candidate.Foreground) &&
            observed.Any(root => root.Parent == 0 && root.Visible && IsCloudProcess(root.ProcessName) &&
                Renderers(observed, root).Skip(1).Any())) throw Ambiguous();
        return candidates;
    }

    private static IEnumerable<GameWindowObservation> Renderers(
        IReadOnlyList<GameWindowObservation> observed, GameWindowObservation root) =>
        observed.Where(child => child.Parent == root.Handle && child.Visible && child.Handle != 0
            && child.ProcessId == root.ProcessId && child.Title == "RenderWindow" && child.Class == "Static");

    internal static IReadOnlyList<GameWindowTarget> Candidates(
        IReadOnlyList<GameWindowObservation> observed, long foreground, long foregroundRoot, int foregroundProcessId)
    {
        var candidates = new List<GameWindowTarget>();
        foreach (var window in observed.Where(window => window.Parent == 0 && window.Visible))
        {
            var handle = new IntPtr(window.Handle);
            var cloud = IsCloudProcess(window.ProcessName);
            // Preserve the local client's established MainWindowHandle path;
            // settings/tool windows in that process are not scan candidates.
            if (!cloud && !window.MainWindow) continue;
            if (handle == IntPtr.Zero || window.ProcessId <= 0) continue;
            var content = handle;
            // Cloud launchers and overlays share the executable. A live render
            // surface owns capture geometry in all three display modes.
            if (cloud)
            {
                var renderers = Renderers(observed, window).Take(2).ToArray();
                if (renderers.Length != 1) continue;
                // The same visible renderer may temporarily have a 0x0 client
                // while minimized. Its area is revalidated after restoration.
                var size = renderers[0].Client.Size;
                if (!window.Minimized && (size.Width <= 0 || size.Height <= 0)) continue;
                content = new IntPtr(renderers[0].Handle);
            }
            var target = new GameWindowTarget(handle, content, window.ProcessId, window.ProcessName, cloud, false);
            candidates.Add(target with { Foreground = IsForeground(target, foreground, foregroundRoot, foregroundProcessId) });
        }
        return candidates;
    }

    internal static bool IsForeground(GameWindowTarget target, long foreground, long foregroundRoot, int processId) =>
        foreground != 0 && processId == target.ProcessId && foregroundRoot == target.Handle.ToInt64()
            && (foreground == target.Handle.ToInt64() || foreground == target.ContentHandle.ToInt64());

    internal static bool IsForeground(GameWindowTarget target)
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground != target.Handle && foreground != target.ContentHandle) return false;
        // GA_ROOT follows child ancestry only. GA_ROOTOWNER would incorrectly
        // accept cloud settings/help/exit overlays owned by the game window.
        return IsForeground(target, foreground.ToInt64(), NativeMethods.GetAncestor(foreground, 2).ToInt64(),
            NativeMethods.WindowProcessId(foreground));
    }

    internal static bool ContentIdentityMatches(GameWindowTarget target, int rootProcessId, int contentProcessId,
        long contentRoot, string title, string windowClass) =>
        OwnerMatches(target, rootProcessId, contentProcessId, contentRoot) &&
            (!target.IsCloud || title == "RenderWindow" && windowClass == "Static");

    private static bool OwnerMatches(GameWindowTarget target, int rootProcessId, int contentProcessId, long contentRoot) =>
        rootProcessId == target.ProcessId && contentProcessId == target.ProcessId &&
        contentRoot == target.Handle.ToInt64() && target.IsCloud == (target.Handle != target.ContentHandle);

    internal static bool IsCurrent(GameWindowTarget target, bool requireUniqueRenderer = false)
    {
        if (!NativeMethods.IsWindow(target.Handle) || !NativeMethods.IsWindow(target.ContentHandle) ||
            NativeMethods.GetAncestor(target.Handle, 2) != target.Handle ||
            !OwnerMatches(target, NativeMethods.WindowProcessId(target.Handle),
                NativeMethods.WindowProcessId(target.ContentHandle), NativeMethods.GetAncestor(target.ContentHandle, 2).ToInt64()))
            return false;
        if (!target.IsCloud) return true;
        return requireUniqueRenderer ? SoleRendererMatches(target, VisibleRenderers(target.Handle, target.ProcessId))
            : IsRenderChild(target.ContentHandle);
    }

    internal static bool SoleRendererMatches(GameWindowTarget target, IEnumerable<IntPtr> renderers) =>
        target.IsCloud && renderers.Take(2).SequenceEqual([target.ContentHandle]);

    // Ask Windows for a match to the fixed renderer identity. Do not read
    // titles from the game, the launcher, overlays or unrelated applications.
    private static bool IsRenderChild(IntPtr child)
    {
        var parent = NativeMethods.GetAncestor(child, 1); // GA_PARENT
        return parent != IntPtr.Zero &&
            FindWindowExW(parent, GetWindow(child, 3), "Static", "RenderWindow") == child; // GW_HWNDPREV
    }

    private static IEnumerable<IntPtr> VisibleRenderers(IntPtr root, int processId) =>
        NativeMethods.EnumerateWindows(root).Where(child => NativeMethods.IsWindowVisible(child) &&
            NativeMethods.WindowProcessId(child) == processId && NativeMethods.GetAncestor(child, 2) == root &&
            IsRenderChild(child));

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string windowClass, string name);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetWindow(IntPtr handle, uint command);

    private delegate bool EnumerateThreadWindow(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumThreadWindows(uint thread, EnumerateThreadWindow callback, IntPtr parameter);

    private static IEnumerable<IntPtr> CloudRoots(Process process)
    {
        var roots = new HashSet<IntPtr>();
        foreach (ProcessThread thread in process.Threads)
        {
            using (thread)
                EnumThreadWindows((uint)thread.Id, (handle, _) => { roots.Add(handle); return true; }, IntPtr.Zero);
        }
        return roots;
    }

    // A bounded, read-only inspection used by the live regression probe. It
    // records no unrelated process metadata or game/account contents.
    internal static IReadOnlyList<GameWindowObservation> Inspect(string requested)
    {
        NativeMethods.TryEnablePerMonitorDpiAwareness();
        var observations = new List<GameWindowObservation>();
        foreach (var name in ProcessNames(requested))
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        var cloud = IsCloudProcess(name);
                        var processId = process.Id;
                        IEnumerable<IntPtr> roots = cloud ? CloudRoots(process) : [process.MainWindowHandle];
                        foreach (var root in roots)
                        {
                            if (root == IntPtr.Zero || !NativeMethods.IsWindowVisible(root) ||
                                NativeMethods.WindowProcessId(root) != processId || NativeMethods.GetAncestor(root, 2) != root) continue;
                            IntPtr[] children = cloud ? VisibleRenderers(root, processId).Take(2).ToArray() : [];
                            if (cloud && children.Length == 0) continue;
                            Add(root, IntPtr.Zero, processId, name, !cloud, NativeMethods.IsIconic(root));
                            foreach (var renderer in children) Add(renderer, root, processId, name, false, false);
                        }
                    }
                    catch (InvalidOperationException) { }
                }
            }
        }
        return observations;
        void Add(IntPtr handle, IntPtr parent, int processId, string name, bool mainWindow, bool minimized)
        {
            try
            {
                observations.Add(new(handle.ToInt64(), parent.ToInt64(), processId, name,
                    parent == IntPtr.Zero ? "" : "RenderWindow", parent == IntPtr.Zero ? "" : "Static",
                    ReadClientRectangle(handle), NativeMethods.IsWindowVisible(handle), mainWindow, minimized));
            }
            catch (InvalidOperationException) { } // Window closed during enumeration.
        }
    }

    internal static Rectangle ReadClientRectangle(IntPtr handle)
    {
        if (!NativeMethods.GetClientRect(handle, out var nativeRect))
            throw new InvalidOperationException("无法读取游戏客户区。");
        Rectangle client = nativeRect;
        if (client.Width <= 0 || client.Height <= 0) return Rectangle.Empty;
        var origin = new NativePoint { X = client.X, Y = client.Y };
        if (!NativeMethods.ClientToScreen(handle, ref origin))
            throw new InvalidOperationException("无法换算游戏窗口坐标。");
        return new(origin.X, origin.Y, client.Width, client.Height);
    }
}
