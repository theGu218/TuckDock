using System;
using System.Runtime.InteropServices;
using System.Text;
using static TuckDock.Services.NativeMethods;

namespace TuckDock.Services;

/// <summary>启动完整性级别判定结论。</summary>
public enum StartupIntegrityAction
{
    /// <summary>允许静默正常启动。</summary>
    Allow,
    /// <summary>允许启动，但当前进程高于桌面外壳（explorer），跨权限拖放可能被系统拦截。</summary>
    AllowWithElevationNotice,
    /// <summary>低完整性（Low）无法控制桌面与任务栏，禁止启动。</summary>
    BlockLow,
}

/// <summary>
/// 桌面图标显示 / 隐藏。
///
/// 原理：定位 explorer 进程里的 <c>SHELLDLL_DefView</c> 与其子窗口 <c>SysListView32</c>，
/// 优先向 <c>SHELLDLL_DefView</c> 发送 Windows 原生「显示桌面图标」切换命令（<c>WM_COMMAND 0x7402</c>），
/// 由 explorer 自己同步更新 Win11 24H2+ 分层画布并保持隐藏期间的桌面右键菜单可用；
/// 仅在原生命令未生效时回退到 <c>SetWindowPos/ShowWindow</c> + 重绘。
/// 不注入 explorer、不结束 explorer，可逆且具备三层恢复保障。
/// </summary>
public static class DesktopIconService
{
    private const uint WM_COMMAND = 0x0111;
    private static readonly IntPtr IDM_TOGGLE_DESKTOP_ICONS = (IntPtr)0x7402;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const uint RDW_INVALIDATE = 0x0001;
    private const uint RDW_ERASE = 0x0004;
    private const uint RDW_ALLCHILDREN = 0x0080;
    private const uint RDW_UPDATENOW = 0x0100;

    /// <summary>判断是否需要对 SHELLDLL_DefView 发送原生 0x7402 翻转命令（仅在状态不同时翻转）。</summary>
    internal static bool ShouldSendNativeToggle(bool currentVisible, bool desiredVisible) => currentVisible != desiredVisible;

    /// <summary>查找桌面图标容器（SysListView32）的窗口句柄。</summary>
    public static bool TryFindListView(out IntPtr hWnd)
    {
        bool ok = TryFindDesktopWindows(out _, out hWnd);
        return ok;
    }

    /// <summary>同时查找 SHELLDLL_DefView 与其下的 SysListView32 句柄。</summary>
    internal static bool TryFindDesktopWindows(out IntPtr defView, out IntPtr listView)
    {
        defView = IntPtr.Zero;
        listView = IntPtr.Zero;

        // 标准结构：Progman → SHELLDLL_DefView → SysListView32
        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            IntPtr view = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view != IntPtr.Zero)
            {
                IntPtr list = FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
                if (list != IntPtr.Zero)
                {
                    defView = view;
                    listView = list;
                    return true;
                }
            }
        }

        // 部分系统（或装了壁纸类软件）会把 SHELLDLL_DefView 挂在某个 WorkerW 下。
        IntPtr foundView = IntPtr.Zero;
        IntPtr foundList = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            var className = new StringBuilder(64);
            GetClassName(top, className, className.Capacity);
            if (className.ToString() != "WorkerW")
            {
                return true;
            }

            IntPtr view = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view == IntPtr.Zero)
            {
                return true;
            }

            IntPtr list = FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
            if (list != IntPtr.Zero)
            {
                foundView = view;
                foundList = list;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        defView = foundView;
        listView = foundList;
        return foundList != IntPtr.Zero;
    }

    /// <summary>设置桌面图标可见性。</summary>
    /// <param name="visible">true 显示、false 隐藏。</param>
    /// <param name="error">失败原因（成功时为空）。</param>
    public static bool TrySetVisible(bool visible, out string error)
    {
        error = string.Empty;

        if (!TryFindDesktopWindows(out IntPtr view, out IntPtr list))
        {
            error = "找不到桌面图标容器（SysListView32），explorer 可能未运行";
            return false;
        }

        int styleBefore = GetWindowLong(list, GWL_STYLE);
        bool visibleBefore = IsWindowVisible(list);
        string mode = "已符合";

        if (ShouldSendNativeToggle(visibleBefore, visible))
        {
            // 优先使用 explorer 原生「显示桌面图标」命令：
            // 在 Win11 24H2/25H2 + 动态壁纸（WS_EX_LAYERED SHELLDLL_DefView）下，
            // 可正确维护合成画布并在隐藏图标时保留桌面空白处右键菜单。
            IntPtr sent = SendMessageTimeout(view, WM_COMMAND, IDM_TOGGLE_DESKTOP_ICONS, IntPtr.Zero, SMTO_ABORTIFHUNG, 1000, out _);
            if (sent != IntPtr.Zero && IsWindowVisible(list) == visible)
            {
                mode = "原生(0x7402)";
            }
            else
            {
                // 极少数外壳不响应 0x7402 时安全回退到直接切换样式位。
                mode = "回退(ShowWindow)";
                SetWindowPos(
                    list,
                    IntPtr.Zero,
                    0,
                    0,
                    0,
                    0,
                    (visible ? SWP_SHOWWINDOW : SWP_HIDEWINDOW)
                        | SWP_NOMOVE
                        | SWP_NOSIZE
                        | SWP_NOZORDER
                        | SWP_NOACTIVATE);
                ShowWindow(list, visible ? SW_SHOW : SW_HIDE);
            }
        }

        if (visible)
        {
            // 触发 SHELLDLL_DefView 及其子控件重绘，避免动态壁纸叠加场景下图标未及时刷新。
            RedrawWindow(view, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_UPDATENOW | RDW_ALLCHILDREN);
        }

        int styleAfter = GetWindowLong(list, GWL_STYLE);
        bool visibleAfter = IsWindowVisible(list);

        LogService.Info(
            $"桌面图标容器 hwnd={list} 目标={(visible ? "显示" : "隐藏")} 方式={mode} "
            + $"styleBefore=0x{styleBefore:X8}(WS_VISIBLE={(styleBefore & WS_VISIBLE) != 0}) "
            + $"styleAfter=0x{styleAfter:X8}(WS_VISIBLE={(styleAfter & WS_VISIBLE) != 0}) "
            + $"IsWindowVisible: {visibleBefore} -> {visibleAfter}");

        if (visibleAfter == visible)
        {
            return true;
        }

        error = visible
            ? $"显示桌面图标失败：调用后仍不可见（hwnd={list} styleBefore=0x{styleBefore:X8} styleAfter=0x{styleAfter:X8}）"
            : $"隐藏桌面图标失败：调用后仍可见（hwnd={list} styleBefore=0x{styleBefore:X8} styleAfter=0x{styleAfter:X8}）";
        return false;
    }

    /// <summary>读取桌面图标当前是否可见。</summary>
    public static bool TryGetVisible(out bool visible)
    {
        visible = false;

        if (!TryFindListView(out IntPtr list))
        {
            return false;
        }

        visible = IsWindowVisible(list);
        return true;
    }

    /// <summary>把当前状态描述成一行日志用的文字。</summary>
    public static string Describe()
    {
        if (!TryGetVisible(out bool visible))
        {
            return "桌面图标容器不可用（explorer 可能没运行）";
        }

        return visible ? "桌面图标：可见" : "桌面图标：已隐藏";
    }

    /// <summary>
    /// 根据当前进程与桌面外壳（explorer）的完整性级别决定启动策略：
    /// 仅拦截真正无法控制桌面/任务栏的 Low；High 与 System 均放行，
    /// 当桌面外壳同为 High（内置 Administrator 账户或关闭 UAC）时静默启动，
    /// 仅当桌面外壳为 Medium 而本进程被提权时返回温和提示。
    /// </summary>
    public static StartupIntegrityAction EvaluateStartupIntegrity(string? currentLevel, string? shellLevel)
    {
        if (string.Equals(currentLevel, "Low", StringComparison.OrdinalIgnoreCase))
        {
            return StartupIntegrityAction.BlockLow;
        }

        bool elevated = string.Equals(currentLevel, "High", StringComparison.OrdinalIgnoreCase)
            || string.Equals(currentLevel, "System", StringComparison.OrdinalIgnoreCase);
        if (elevated && string.Equals(shellLevel, "Medium", StringComparison.OrdinalIgnoreCase))
        {
            return StartupIntegrityAction.AllowWithElevationNotice;
        }

        return StartupIntegrityAction.Allow;
    }

    /// <summary>
    /// 读取当前进程的完整性级别（Low / Medium / High / System）。
    /// 低完整性进程无法向 explorer（中完整性）发送窗口消息，
    /// 会导致 ShowWindow / SetWindowPos 静默无效。
    /// </summary>
    public static string GetProcessIntegrityLevel() => GetProcessIntegrityLevel(GetCurrentProcess());

    /// <summary>读取桌面外壳（explorer.exe）的完整性级别；读取失败返回 null。</summary>
    public static string? GetShellIntegrityLevel()
    {
        IntPtr hwnd = FindWindow("Shell_TrayWnd", null);
        if (hwnd == IntPtr.Zero)
        {
            hwnd = FindWindow("Progman", null);
        }
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        GetWindowThreadProcessId(hwnd, out int pid);
        if (pid <= 0)
        {
            return null;
        }

        IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            string level = GetProcessIntegrityLevel(process);
            return level.StartsWith("unknown", StringComparison.OrdinalIgnoreCase) ? null : level;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static string GetProcessIntegrityLevel(IntPtr processHandle)
    {
        if (!TryReadIntegrityRid(processHandle, out int rid, out string? error))
            return "unknown(" + error + ")";
        return rid switch
        {
            0x1000 => "Low",
            0x2000 => "Medium",
            0x3000 => "High",
            0x4000 => "System",
            _ => "0x" + rid.ToString("X4"),
        };
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        IntPtr lParam,
        uint flags,
        uint timeout,
        out IntPtr result);

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);
}
