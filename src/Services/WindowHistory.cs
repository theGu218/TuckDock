using System;
using System.Collections.Generic;
using System.Linq;

namespace TuckDock.Services;

// 只保存近期窗口句柄。决策始终以点击时仍存在的候选窗口为准。
internal sealed class WindowHistory
{
    private readonly List<IntPtr> _recent = new();

    internal void Visit(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return;
        _recent.Remove(handle);
        _recent.Insert(0, handle);
        if (_recent.Count > 256) _recent.RemoveAt(256);
    }

    internal IntPtr Choose(IntPtr[] live, IntPtr foreground)
    {
        if (live.Contains(foreground)) return IntPtr.Zero;
        foreach (var handle in _recent)
            if (live.Contains(handle)) return handle;
        return live.FirstOrDefault();
    }

    internal static IntPtr Step(IntPtr[] live, IntPtr current, int delta)
    {
        if (live.Length < 2 || delta == 0) return IntPtr.Zero;
        int index = Array.IndexOf(live, current);
        if (index < 0) return live[0];
        return live[(index - Math.Sign(delta) + live.Length) % live.Length];
    }
}

internal enum HoverSyncAction { Defer, DotsOnly, Full }

/// <summary>顶层窗口事件过滤与悬停同步决策（策略 1），独立为纯逻辑以便单元测试。</summary>
internal static class WindowSyncPolicy
{
    internal const uint EventSystemForeground = 0x0003;
    internal const uint EventObjectDestroy = 0x8001;
    internal const uint EventObjectShow = 0x8002;
    internal const uint EventObjectHide = 0x8003;

    internal static bool ShouldNotifyWindowEvent(
        uint kind, IntPtr window, int obj, int child, bool isChildOrOwned, bool isToolWindow)
    {
        if (window == IntPtr.Zero) return false;
        if (kind == EventSystemForeground) return true;
        if (kind is not (EventObjectDestroy or EventObjectShow or EventObjectHide)) return false;
        if (obj != 0 || child != 0) return false;
        if (kind == EventObjectDestroy) return true;
        return !isChildOrOwned && !isToolWindow;
    }

    internal static HoverSyncAction DecideHoverSync(
        bool hovering, bool explicitClose, bool preview, bool sameLayoutAndUnpinned)
    {
        if (!hovering || explicitClose) return sameLayoutAndUnpinned ? HoverSyncAction.DotsOnly : HoverSyncAction.Full;
        if (preview) return HoverSyncAction.Defer;
        return sameLayoutAndUnpinned ? HoverSyncAction.DotsOnly : HoverSyncAction.Defer;
    }

    /// <summary>
    /// 维护临时运行区图标的稳定开启顺序：已在列表中的应用保持原位不随前台 Z 序来回跳动，
    /// 已退出的应用被移除，新打开的应用统一追加到最右侧。
    /// </summary>
    internal static List<string> StabilizeRunningOrder(IReadOnlyList<string> previousOrder, IReadOnlyList<string> currentKeys)
    {
        var present = new HashSet<string>(currentKeys, StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(currentKeys.Count);
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < previousOrder.Count; i++)
        {
            string key = previousOrder[i];
            if (present.Contains(key) && added.Add(key)) result.Add(key);
        }
        for (int i = 0; i < currentKeys.Count; i++)
        {
            string key = currentKeys[i];
            if (added.Add(key)) result.Add(key);
        }
        return result;
    }

    private static readonly string[] WeekdaysZh = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
    private static readonly string[] WeekdaysEn = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };

    /// <summary>格式化状态区时钟：右下角胶囊采用双行（时分/月日），顶栏采用单行紧凑格式（月日 星期 时分）。</summary>
    internal static string FormatStatusClock(DateTime now, bool topBar, string language)
    {
        if (!topBar) return now.ToString("HH:mm") + "\n" + now.ToString("MM/dd");
        int day = (int)now.DayOfWeek;
        string week = language == "en-US" ? WeekdaysEn[day] : WeekdaysZh[day];
        return $"{now:MM/dd} {week} {now:HH:mm}";
    }

    /// <summary>将前台窗口信息归一化为顶部状态栏左侧显示的应用名。</summary>
    internal static string FormatForegroundAppLabel(
        string? className, string? windowTitle, string? fileDescription, string? exePath, string language)
    {
        bool en = language == "en-US";
        string desktop = en ? "Desktop" : "桌面";
        if (string.Equals(className, "Progman", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(className, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(className, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(className, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(windowTitle, "Program Manager", StringComparison.OrdinalIgnoreCase))
            return desktop;

        string exeName = string.IsNullOrWhiteSpace(exePath) ? "" : System.IO.Path.GetFileNameWithoutExtension(exePath);
        if (string.Equals(exeName, "explorer", StringComparison.OrdinalIgnoreCase))
            return en ? "File Explorer" : "文件资源管理器";

        if (!string.IsNullOrWhiteSpace(fileDescription))
        {
            string desc = fileDescription!.Trim();
            if (desc.Length > 0 && !desc.Equals("Application", StringComparison.OrdinalIgnoreCase))
                return desc;
        }
        if (!string.IsNullOrWhiteSpace(exeName)) return exeName;
        if (!string.IsNullOrWhiteSpace(windowTitle)) return windowTitle!.Trim();
        return desktop;
    }
}
