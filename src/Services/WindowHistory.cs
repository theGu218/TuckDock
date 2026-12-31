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

    /// <summary>根据 WINDOWPLACEMENT.Flags 选择还原命令：原本最大化则直接 SW_SHOWMAXIMIZED，避免还原变窗口模式。</summary>
    internal static int RestoreShowCommand(int placementFlags) =>
        (placementFlags & NativeMethods.WPF_RESTORETOMAXIMIZED) != 0
            ? NativeMethods.SW_SHOWMAXIMIZED
            : NativeMethods.SW_RESTORE;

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
}

/// <summary>
/// 追踪收到系统闪烁提醒（HSHELL_FLASH / 0x8006）的后台窗口及其应用标识，
/// 供主栏、文件夹与叠放图标展示橙色新消息提醒；无闪烁时集合为空、零轮询开销。
/// </summary>
internal sealed class FlashTracker
{
    internal const int HShellFlash = 0x8006;

    private readonly struct Entry(string path, string ownerPath, string aumid)
    {
        internal readonly string Path = path;
        internal readonly string OwnerPath = ownerPath;
        internal readonly string Aumid = aumid;
    }

    private readonly Dictionary<IntPtr, Entry> _flashing = new();

    internal int Count => _flashing.Count;

    internal static bool IsFlashShellEvent(IntPtr wParam) => (wParam.ToInt64() & 0xFFFF) == HShellFlash;

    internal bool MarkFlashing(IntPtr hwnd, IntPtr foreground, string path, string ownerPath, string aumid)
    {
        if (hwnd == IntPtr.Zero || hwnd == foreground || (string.IsNullOrWhiteSpace(path) && string.IsNullOrWhiteSpace(aumid)))
            return false;
        bool isNew = !_flashing.ContainsKey(hwnd);
        _flashing[hwnd] = new Entry(path, ownerPath, aumid);
        return isNew;
    }

    internal bool ClearHandle(IntPtr hwnd) => hwnd != IntPtr.Zero && _flashing.Remove(hwnd);

    internal bool ClearMatching(string appKey)
    {
        if (_flashing.Count == 0 || string.IsNullOrWhiteSpace(appKey)) return false;
        var toRemove = _flashing
            .Where(kv => ShortcutExport.MatchesAppKey(appKey, kv.Value.Path, kv.Value.OwnerPath, kv.Value.Aumid))
            .Select(kv => kv.Key)
            .ToList();
        foreach (var h in toRemove) _flashing.Remove(h);
        return toRemove.Count > 0;
    }

    internal bool Prune(Func<IntPtr, bool> isLive, IntPtr foreground)
    {
        if (_flashing.Count == 0) return false;
        var stale = _flashing.Keys.Where(h => h == foreground || !isLive(h)).ToList();
        foreach (var h in stale) _flashing.Remove(h);
        return stale.Count > 0;
    }

    internal bool IsFlashingKey(string? appKey)
    {
        if (_flashing.Count == 0 || string.IsNullOrWhiteSpace(appKey)) return false;
        foreach (var entry in _flashing.Values)
            if (ShortcutExport.MatchesAppKey(appKey, entry.Path, entry.OwnerPath, entry.Aumid))
                return true;
        return false;
    }

    internal bool Contains(IntPtr hwnd) => _flashing.ContainsKey(hwnd);
}

/// <summary>隐藏态新消息提醒策略（自动探头与底边呼吸光条），独立为纯逻辑以便单元测试。</summary>
internal static class FlashAlertPolicy
{
    internal const int DefaultPeekMs = 2600;

    internal static bool ShouldPeekOnMessage(
        bool alertEnabled, bool peekEnabled, bool autoHideEnabled, bool dockExpanded, bool fullScreen) =>
        alertEnabled && peekEnabled && autoHideEnabled && !dockExpanded && !fullScreen;

    internal static bool ShouldShowEdgeGlow(
        bool alertEnabled, bool edgeGlowEnabled, bool hasFlashing, bool dockVisibleOrExpanded, bool fullScreen) =>
        alertEnabled && edgeGlowEnabled && hasFlashing && !dockVisibleOrExpanded && !fullScreen;

    internal static bool ShouldKeepPeekAlive(
        long nowMs, long peekUntilMs, bool fullScreen, bool manualCollapsed, bool hasFlashing) =>
        peekUntilMs > 0 && nowMs < peekUntilMs && !fullScreen && !manualCollapsed && hasFlashing;
}

/// <summary>
/// 记录通过 Dock 一键最小化共同收起的多窗口批次（不含原本就手动最小化的窗口），
/// 以便再次点击同一应用图标时对称还原整批窗口，并把原前台窗口置顶激活。
/// </summary>
internal sealed class MinimizedBatchTracker
{
    private sealed class Batch(List<IntPtr> handles, IntPtr primary)
    {
        internal readonly List<IntPtr> Handles = handles;
        internal readonly IntPtr Primary = primary;
    }

    private readonly Dictionary<string, Batch> _batches = new(StringComparer.OrdinalIgnoreCase);

    internal void Record(string appKey, IEnumerable<IntPtr> minimizedHandles, IntPtr primaryHandle)
    {
        if (string.IsNullOrWhiteSpace(appKey)) return;
        var list = minimizedHandles.Where(h => h != IntPtr.Zero).Distinct().ToList();
        if (list.Count < 2) { _batches.Remove(appKey); return; }
        IntPtr primary = list.Contains(primaryHandle) ? primaryHandle : list[list.Count - 1];
        _batches[appKey] = new Batch(list, primary);
    }

    internal (List<IntPtr> OrderedHandles, IntPtr Primary)? ConsumeForRestore(
        string appKey, IReadOnlyList<(IntPtr Handle, bool IsMinimized)> currentWindows, IntPtr preferredPrimary = default)
    {
        if (string.IsNullOrWhiteSpace(appKey) || !_batches.TryGetValue(appKey, out var batch))
            return null;
        _batches.Remove(appKey);
        if (currentWindows.Count < 2 || currentWindows.Any(w => !w.IsMinimized))
            return null;
        var liveSet = new HashSet<IntPtr>(currentWindows.Select(w => w.Handle));
        var alive = batch.Handles.Where(liveSet.Contains).ToList();
        if (alive.Count < 2) return null;
        IntPtr primary = preferredPrimary != IntPtr.Zero && alive.Contains(preferredPrimary)
            ? preferredPrimary
            : (alive.Contains(batch.Primary) ? batch.Primary : alive[alive.Count - 1]);
        var ordered = alive.Where(h => h != primary).ToList();
        ordered.Add(primary);
        return (ordered, primary);
    }

    internal void Clear(string appKey)
    {
        if (!string.IsNullOrWhiteSpace(appKey)) _batches.Remove(appKey);
    }
}

/// <summary>主栏图标实时左右拖动重排与外部拖放落点计算的纯数学函数。</summary>
internal static class DockDragMath
{
    internal static int ComputeSlotIndex(double draggedCenterX, double firstSlotLeft, double pitch, int count)
    {
        if (count <= 1 || pitch <= 0) return 0;
        int raw = (int)Math.Floor((draggedCenterX - firstSlotLeft) / pitch);
        return Math.Max(0, Math.Min(count - 1, raw));
    }

    internal static int NearestInsertIndex(double pointerX, IReadOnlyList<(double Left, double Width)> tileBounds)
    {
        for (int i = 0; i < tileBounds.Count; i++)
        {
            double mid = tileBounds[i].Left + tileBounds[i].Width * 0.5;
            if (pointerX < mid) return i;
        }
        return tileBounds.Count;
    }

    internal static bool ReorderInPlace<T>(IList<T> items, int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= items.Count || toIndex < 0 || toIndex >= items.Count || fromIndex == toIndex)
            return false;
        T moved = items[fromIndex];
        items.RemoveAt(fromIndex);
        items.Insert(toIndex, moved);
        return true;
    }

    internal static bool ShouldHandoffExternal(double pointerY, double panelTop, double panelHeight, double threshold = 48.0) =>
        pointerY < panelTop - threshold || pointerY > panelTop + panelHeight + threshold;
}
