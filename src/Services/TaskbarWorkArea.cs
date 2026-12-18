using System;
using System.IO;
using System.Runtime.InteropServices;

namespace TuckDock.Services;

[StructLayout(LayoutKind.Sequential)]
internal struct AreaRect(int left, int top, int right, int bottom)
{
    public int Left = left, Top = top, Right = right, Bottom = bottom;
    public override string ToString() => $"{Left},{Top},{Right},{Bottom}";
}

/// <summary>仅处理主屏底部任务栏独占的条带。保留其他应用占用的边，变更不写入用户配置。</summary>
internal sealed class TaskbarWorkArea
{
    private readonly string _flag;

    internal TaskbarWorkArea(string directory) =>
        _flag = Path.Combine(directory, TaskbarVisibilityController.FlagFileName);

    internal static bool TryExpand(AreaRect work, AreaRect tray, AreaRect screen, out AreaRect expanded)
    {
        expanded = work;
        if (work.Left < 0 || work.Left >= work.Right || work.Right > screen.Right ||
            work.Top < 0 || work.Top >= work.Bottom || work.Bottom >= screen.Bottom ||
            tray.Top != work.Bottom || tray.Bottom != screen.Bottom ||
            tray.Left != 0 || tray.Right != screen.Right) return false;
        expanded.Bottom = screen.Bottom;
        return true;
    }

    private static AreaRect Screen => new(0, 0, GetSystemMetrics(0), GetSystemMetrics(1));
    private static bool Read(out AreaRect work) => SystemParametersInfo(0x30, 0, out work, 0);
    private static bool Apply(AreaRect previous, AreaRect rect)
    {
        // 广播 WM_SETTINGCHANGE 会让 Explorer 立即重新占用刚释放的底部。
        // 只更新本次会话。仅调整仍严格贴合旧工作区的最大化窗口，保留还原尺寸和焦点。
        if (!Read(out var now) || !now.Equals(previous) ||
            !SetWorkArea(0x2f, 0, ref rect, 0) || !Read(out var applied) || !applied.Equals(rect)) return false;
        EnumWindows((h, _) => {
            if (!IsWindowVisible(h) || !IsZoomed(h) || IsIconic(h) ||
                DwmGetWindowAttribute(h, 9, out var frame, 16) != 0 || !frame.Equals(previous) ||
                !GetWindowRect(h, out var raw)) return true;
            int height = raw.Bottom - raw.Top + rect.Bottom - previous.Bottom;
            // SWP_NOMOVE | NOZORDER | NOACTIVATE | NOOWNERZORDER | ASYNCWINDOWPOS
            if (height > 0 && !SetWindowPos(h, IntPtr.Zero, 0, 0, raw.Right - raw.Left, height, 0x4216))
                LogService.Warn("最大化窗口未响应工作区更新");
            return true;
        }, IntPtr.Zero);
        return true;
    }

    internal static bool NeedsAreaRecord(string[] existingLines, string areaLine)
    {
        for (int i = existingLines.Length - 1; i >= 0; i--)
        {
            if (existingLines[i].StartsWith("area=", StringComparison.Ordinal))
                return !string.Equals(existingLines[i].Trim(), areaLine, StringComparison.Ordinal);
        }
        return true;
    }

    internal void Release() => ReleaseCore(isMaintain: false);

    /// <summary>运行期轻量维持：仅当工作区被全屏游戏/锁屏/系统布局重新扣回底边时，重新释放并铺满最大化窗口。</summary>
    internal void EnsureReleased() => ReleaseCore(isMaintain: true);

    private void ReleaseCore(bool isMaintain)
    {
        try
        {
            var screen = Screen;
            if (!Read(out var work)) return;
            // 快速路径：工作区已贴合屏幕底边，直接跳过，避免定时轮询产生多余开销。
            if (work.Bottom >= screen.Bottom) return;
            if (!TaskbarService.TryFindTaskbar(out var hwnd) || !GetWindowRect(hwnd, out var tray) ||
                !TryExpand(work, tray, screen, out var full)) return;
            // 将恢复坐标和已有的任务栏恢复记录绑定。记录不可写时保留原工作区。
            if (!File.Exists(_flag)) return;
            string areaLine = $"area={work},{screen.Right},{screen.Bottom}";
            string[] existing = File.ReadAllLines(_flag);
            if (NeedsAreaRecord(existing, areaLine))
                File.AppendAllText(_flag, areaLine + Environment.NewLine);
            if (!Apply(work, full)) LogService.Warn("Windows 未确认工作区扩展");
            else LogService.Info((isMaintain ? "检测到工作区被系统重置，已重新释放 " : "任务栏工作区 ") + $"{work} -> {full}");
        }
        catch (Exception ex) { LogService.Warn("保留系统工作区 " + ex.Message); }
    }

    internal static bool TryRestoreRect(string line, AreaRect current, AreaRect screen, out AreaRect original)
    {
        original = current;
        if (!line.StartsWith("area=", StringComparison.Ordinal)) return false;
        var parts = line.Substring(5).Split(',');
        var values = new int[6];
        if (parts.Length != values.Length) return false;
        for (int i = 0; i < values.Length; i++)
            if (!int.TryParse(parts[i], out values[i])) return false;
        if (screen.Right != values[4] || screen.Bottom != values[5]) return false;
        original = new AreaRect(values[0], values[1], values[2], values[3]);
        var tray = new AreaRect(0, original.Bottom, screen.Right, screen.Bottom);
        return TryExpand(original, tray, screen, out var full) && current.Equals(full);
    }

    internal bool Restore()
    {
        try
        {
            if (!File.Exists(_flag)) return true;
            var lines = File.ReadAllLines(_flag);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                if (!lines[i].StartsWith("area=", StringComparison.Ordinal)) continue;
                if (!Read(out var current)) return false;
                // 分辨率或边界已变化时，以 Windows 当前布局为准。
                if (!TryRestoreRect(lines[i], current, Screen, out var old)) return true;
                if (!TaskbarService.TryFindTaskbar(out var hwnd) || !GetWindowRect(hwnd, out var bar)) return false;
                if (bar.Top != old.Bottom || bar.Bottom != current.Bottom) return true;
                return Apply(current, old);
            }
            return true;
        }
        catch (Exception ex) { LogService.Warn("恢复工作区失败 " + ex.Message); return false; }
    }

    private delegate bool WindowCallback(IntPtr hwnd, IntPtr context);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr context);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int key, out AreaRect rect, int size);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out AreaRect rect);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint param, out AreaRect rect, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SetWorkArea(uint action, uint param, ref AreaRect rect, uint flags);
}
