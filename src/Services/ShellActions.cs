using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using static TuckDock.Services.NativeMethods;

namespace TuckDock.Services;

internal static class ShellActions
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public KeyData Data;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyData
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public UIntPtr Extra;
        // INPUT 的联合体还需要容下 MOUSEINPUT。
        public uint Padding1, Padding2;
    }
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

    internal static bool Keys(params ushort[] keys)
    {
        Input Key(ushort vk, bool up) => new() { Type = 1, Data = new KeyData {
            Key = vk, Scan = (ushort)MapVirtualKey(vk, 0),
            Flags = (up ? 2u : 0u) | (vk == 0x5b || vk >= 0xad ? 1u : 0u) } };
        var inputs = keys.Select(k => Key(k, false)).Concat(keys.Reverse().Select(k => Key(k, true))).ToArray();
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length) return true;
        LogService.Warn("系统快捷键未送达");
        return false;
    }

    /// <summary>
    /// 切换 Windows 开始菜单：优先直接向资源管理器任务栏主窗投递原生 SC_TASKLIST 命令，
    /// 不走模拟键盘，因此前台为管理员权限窗口或游戏拦截 Win 键时也不会被 UIPI/钩子吞掉，
    /// 且任务栏隐藏状态下同样有效；找不到任务栏时再回退到 Win 键注入。
    /// </summary>
    internal static bool OpenStartMenu()
    {
        const uint wmSysCommand = 0x0112;
        const int scTaskList = 0xF130;
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero && PostMessage(tray, wmSysCommand, (IntPtr)scTaskList, IntPtr.Zero))
            return true;
        return Keys(0x5b);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blur { public int Flags, Enable; public IntPtr Region; public int Transition; }
    [DllImport("dwmapi.dll")] private static extern int DwmEnableBlurBehindWindow(IntPtr hwnd, ref Blur blur);

    internal static void Glass(Window window, AppSettings settings) =>
        Glass(window, settings, settings.Alpha, settings.Glass);

    internal static void Glass(Window window, AppSettings settings, int effectiveAlpha, bool effectiveGlass) =>
        Glass(window, settings.Radius, effectiveAlpha, effectiveGlass);

    internal static void Glass(Window window, int radiusDip, int effectiveAlpha, bool effectiveGlass)
    {
        if (PresentationSource.FromVisual(window)?.CompositionTarget is not { } target || window.ActualWidth == 0) return;
        double dpi = target.TransformToDevice.M11;
        int diameter = (int)(radiusDip * 2 * dpi);
        var blur = new Blur { Flags = 1 };
        if (effectiveGlass && effectiveAlpha > 0)
        {
            int inset = (int)Math.Round(((FrameworkElement)window.Content).Margin.Left * dpi);
            int top = (int)Math.Round(((FrameworkElement)window.Content).Margin.Top * dpi);
            blur.Region = CreateRoundRectRgn(inset, top, (int)(window.ActualWidth * dpi) - inset + 1,
                (int)(window.ActualHeight * dpi) - inset + 1, diameter, diameter);
            if (blur.Region != IntPtr.Zero) { blur.Enable = 1; blur.Flags = 3; }
        }
        try { DwmEnableBlurBehindWindow(new WindowInteropHelper(window).Handle, ref blur); }
        finally { if (blur.Region != IntPtr.Zero) DeleteObject(blur.Region); }
    }
}

internal enum ActivateResult { Activated, Minimized, ElevatedBlocked, Closed }
internal enum CloseResult { Sent, ElevatedBlocked, Closed }

internal sealed class AppWindow
{
    internal IntPtr Handle;
    private int _pid;
    internal static IntPtr Foreground => GetForegroundWindow();
    internal static IntPtr ActiveForeground
    {
        get
        {
            var fg = GetForegroundWindow();
            return fg != IntPtr.Zero && !IsIconic(fg) ? fg : IntPtr.Zero;
        }
    }
    internal bool Live => IsWindowVisible(Handle) && GetWindowThreadProcessId(Handle, out int pid) != 0 && pid == _pid;

    internal CloseResult RequestClose()
    {
        if (!Live) return CloseResult.Closed;
        if (IsHigherIntegrity()) return CloseResult.ElevatedBlocked;
        const uint close = 0x0010;
        return PostMessage(Handle, close, IntPtr.Zero, IntPtr.Zero) ? CloseResult.Sent : CloseResult.ElevatedBlocked;
    }
    internal string Title = "", Path = "", Aumid = "", OwnerPath = "";
    internal string CanonicalKey => !string.IsNullOrEmpty(OwnerPath) ? OwnerPath : Path;

    internal bool Matches(string? key) => ShortcutExport.MatchesAppKey(key, Path, OwnerPath, Aumid);

    internal IEnumerable<string> MatchKeys()
    {
        if (!string.IsNullOrEmpty(Path)) yield return Path;
        if (!string.IsNullOrEmpty(OwnerPath)) yield return OwnerPath;
        if (!string.IsNullOrEmpty(Aumid)) yield return "aumid:" + Aumid;
    }

    // 保留静态包装以兼容 probe/windows.ps1 通过反射直接调用 AppWindow.ShowWindowAsync / IsIconic。
    private static bool ShowWindowAsync(IntPtr hwnd, int command) => NativeMethods.ShowWindowAsync(hwnd, command);
    private static bool IsIconic(IntPtr hwnd) => NativeMethods.IsIconic(hwnd);

    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern void SwitchToThisWindow(IntPtr hwnd, bool altTab);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder aumid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)] private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)] private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size, Usage, ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    private static readonly int Self = Process.GetCurrentProcess().Id;
    private static readonly int SelfIntegrity = ReadIntegrityRid(GetCurrentProcess());

    private static Dictionary<int, int> SnapshotParents()
    {
        var map = new Dictionary<int, int>();
        IntPtr snap = CreateToolhelp32Snapshot(2, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
        try
        {
            var entry = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (Process32First(snap, ref entry))
            {
                do { map[(int)entry.ProcessId] = (int)entry.ParentProcessId; }
                while (Process32Next(snap, ref entry));
            }
        }
        finally { CloseHandle(snap); }
        return map;
    }

    private static string? QueryProcessPath(int pid, Dictionary<int, string?> cache)
    {
        if (cache.TryGetValue(pid, out var cached)) return cached;
        string? result = null;
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024);
                int sz = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref sz)) result = sb.ToString();
            }
            finally { CloseHandle(h); }
        }
        cache[pid] = result;
        return result;
    }

    private static string ReadAumid(IntPtr process)
    {
        try
        {
            uint len = 256;
            var sb = new StringBuilder(256);
            return GetApplicationUserModelId(process, ref len, sb) == 0 ? sb.ToString() : "";
        }
        catch (EntryPointNotFoundException) { return ""; }
    }

    private static int ReadIntegrityRid(IntPtr process) =>
        TryReadIntegrityRid(process, out int rid, out _) ? rid : -1;

    internal bool IsHigherIntegrity()
    {
        if (SelfIntegrity < 0 || _pid <= 0) return false;
        IntPtr p = OpenProcess(0x1000, false, _pid);
        if (p == IntPtr.Zero) return false;
        try
        {
            int rid = ReadIntegrityRid(p);
            return rid > SelfIntegrity;
        }
        finally { CloseHandle(p); }
    }

    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out AreaRect rect);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint key, out byte alpha, out uint flags);
    private static long _nextScan;
    private static readonly List<(AreaRect Rect, bool Zoomed)> Frames = new();
    private static bool _fullscreen, _anyOnPrimary;

    // 两个窗口共用一次轻量扫描，不读取应用标题、图标或进程路径。
    internal static (bool Maximized, bool Ordinary, bool Any, bool FullScreen) Coverage(long now, AreaRect area, int width, int height)
    {
        if (now >= _nextScan)
        {
            _nextScan = now + 150;
            Frames.Clear();
            _fullscreen = _anyOnPrimary = false;
            var foreground = GetForegroundWindow();
            var cls = new StringBuilder(128);
            EnumWindows((h, _) => {
                if (!IsWindowVisible(h) || IsIconic(h) || GetWindow(h, 4) != IntPtr.Zero) return true;
                int ex = GetWindowLong(h, -20);
                byte lAlpha = 255;
                bool hasAlpha = (ex & 0x80000) != 0 &&
                    GetLayeredWindowAttributes(h, out uint _, out lAlpha, out uint lFlags) && (lFlags & 0x2) != 0;
                if (DockAvoidance.IsIgnoredOverlay(ex, hasAlpha, lAlpha)) return true;
                GetWindowThreadProcessId(h, out int pid);
                if (pid == Self || (DwmGetWindowAttribute(h, 14, out int cloak, 4) == 0 && cloak != 0) ||
                    DwmGetWindowAttribute(h, 9, out AreaRect r, 16) != 0 || r.Right <= r.Left || r.Bottom <= r.Top) return true;
                GetClassName(h, cls, cls.Capacity);
                if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                    or "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow") return true;
                if (r.Right-r.Left < 10 || r.Bottom-r.Top < 10) return true;
                // 桌面常驻只看主屏。遮挡判断按栏的实际位置，不能先丢弃其他屏幕上的窗口。
                _anyOnPrimary |= DockAvoidance.Overlaps(r, new AreaRect(0, 0, width, height));
                Frames.Add((r, IsZoomed(h)));
                if (h == foreground)
                {
                    int clientH = GetClientRect(h, out var cr) ? cr.Bottom - cr.Top : 0;
                    _fullscreen = DockAvoidance.FullScreen(r, clientH, width, height, IsZoomed(h), (GetWindowLong(h, -16) & 0xc00000) == 0xc00000);
                }
                return true;
            }, IntPtr.Zero);
        }
        bool maximized = false, ordinary = false;
        foreach (var frame in Frames)
            if (DockAvoidance.Overlaps(frame.Rect, area))
            {
                if (frame.Zoomed) maximized = true;
                else ordinary = true;
            }
        return (maximized, ordinary, _anyOnPrimary, _fullscreen);
    }

    internal static bool IsRunning(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        bool byAumid = path.StartsWith("aumid:", StringComparison.OrdinalIgnoreCase);
        if (!byAumid && !System.IO.Path.IsPathRooted(path)) return false;
        string expectedAumid = byAumid ? path.Substring(6) : "";
        using var self = Process.GetCurrentProcess();
        var processes = byAumid
            ? Process.GetProcesses()
            : Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(path));
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    if (process.SessionId != self.SessionId) continue;
                    var handle = OpenProcess(0x1000, false, process.Id);
                    if (handle == IntPtr.Zero) continue;
                    try
                    {
                        if (byAumid)
                        {
                            if (ReadAumid(handle).Equals(expectedAumid, StringComparison.OrdinalIgnoreCase)) return true;
                        }
                        else
                        {
                            var name = new StringBuilder(32768);
                            int size = name.Capacity;
                            if (QueryFullProcessImageName(handle, 0, name, ref size) &&
                                name.ToString().Equals(path, StringComparison.OrdinalIgnoreCase)) return true;
                        }
                    }
                    finally { CloseHandle(handle); }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                { /* 进程已退出或无权读取，不凭同名判定。 */ }
            }
            return false;
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    internal static List<AppWindow> Read()
    {
        var result = new List<AppWindow>();
        var parents = SnapshotParents();
        var pathCache = new Dictionary<int, string?>();
        EnumWindows((h, _) => {
            if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero || (GetWindowLong(h, -20) & 0x80) != 0) return true;
            GetWindowThreadProcessId(h, out int pid);
            if (pid == Self || pid == 0 || (DwmGetWindowAttribute(h, 14, out int cloak, 4) == 0 && cloak != 0)) return true;
            var text = new StringBuilder(512);
            if (GetWindowText(h, text, text.Capacity) == 0 || text.ToString() == "Program Manager") return true;
            var process = OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return true;
            try
            {
                var path = new StringBuilder(1024);
                int size = path.Capacity;
                if (QueryFullProcessImageName(process, 0, path, ref size))
                {
                    string exe = path.ToString();
                    pathCache[pid] = exe;
                    string aumid = ReadAumid(process);
                    string owner = ShortcutExport.ResolveOwnerPath(pid, exe,
                        p => parents.TryGetValue(p, out int pp) ? pp : 0,
                        p => QueryProcessPath(p, pathCache));
                    result.Add(new AppWindow { Handle = h, _pid = pid, Title = text.ToString(), Path = exe, Aumid = aumid, OwnerPath = owner });
                }
            }
            finally { CloseHandle(process); }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>按单个窗口句柄解析所属进程路径、同树主程序与 AUMID，用于闪烁事件等即时查询（包含附属聊天窗）。</summary>
    internal static AppWindow? FromHandle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd)) return null;
        GetWindowThreadProcessId(hwnd, out int pid);
        if (pid == Self || pid == 0) return null;
        var process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            int size = path.Capacity;
            if (!QueryFullProcessImageName(process, 0, path, ref size)) return null;
            string exe = path.ToString();
            string aumid = ReadAumid(process);
            var parents = SnapshotParents();
            var pathCache = new Dictionary<int, string?> { [pid] = exe };
            string owner = ShortcutExport.ResolveOwnerPath(pid, exe,
                p => parents.TryGetValue(p, out int pp) ? pp : 0,
                p => QueryProcessPath(p, pathCache));
            var text = new StringBuilder(512);
            GetWindowText(hwnd, text, text.Capacity);
            return new AppWindow { Handle = hwnd, _pid = pid, Title = text.ToString(), Path = exe, Aumid = aumid, OwnerPath = owner };
        }
        finally { CloseHandle(process); }
    }

    internal bool IsMinimized => Live && IsIconic(Handle);

    private int RestoreCommand()
    {
        var wp = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        return GetWindowPlacement(Handle, ref wp)
            ? WindowSyncPolicy.RestoreShowCommand(wp.Flags)
            : SW_RESTORE;
    }

    internal ActivateResult Minimize()
    {
        if (!Live) return ActivateResult.Closed;
        if (IsIconic(Handle)) return ActivateResult.Minimized;
        bool elevated = IsHigherIntegrity();
        ShowWindowAsync(Handle, SW_MINIMIZE);
        return elevated ? ActivateResult.ElevatedBlocked : ActivateResult.Minimized;
    }

    /// <summary>还原最小化窗口并保留原本最大化/普通形态，用于多窗口对称批量还原时的背景窗口。</summary>
    internal ActivateResult RestoreOnly()
    {
        if (!Live) return ActivateResult.Closed;
        if (!IsIconic(Handle)) return ActivateResult.Activated;
        bool elevated = IsHigherIntegrity();
        ShowWindowAsync(Handle, RestoreCommand());
        return elevated ? ActivateResult.ElevatedBlocked : ActivateResult.Activated;
    }

    internal ActivateResult Activate(bool toggle = true)
    {
        if (!Live) return ActivateResult.Closed;
        bool elevated = IsHigherIntegrity();
        bool iconic = IsIconic(Handle);
        if (GetForegroundWindow() == Handle && !iconic)
            return toggle ? Minimize() : ActivateResult.Activated;
        int restoreCmd = iconic ? RestoreCommand() : 0;
        if (iconic) ShowWindowAsync(Handle, restoreCmd);
        bool ok = SetForegroundWindow(Handle);
        // ShowWindowAsync 异步还原尚未落地时 IsIconic 仍短暂为 true：
        // 若再补调 SwitchToThisWindow，系统会收到二次还原把最大化窗口打回窗口模式。
        if (!ok || GetForegroundWindow() != Handle)
        {
            if (!iconic || restoreCmd != SW_SHOWMAXIMIZED)
                SwitchToThisWindow(Handle, true);
        }
        if (elevated && (GetForegroundWindow() != Handle || (!iconic && IsIconic(Handle))))
            return ActivateResult.ElevatedBlocked;
        return ActivateResult.Activated;
    }
}
