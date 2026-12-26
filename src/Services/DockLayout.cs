using System;

namespace TuckDock.Services;

// 只分配格数、间距与图标尺寸。调用方始终保留完整顺序，宽度变化不修改固定列表。
internal readonly struct DockLayout(int size, int gap, int tools, int pins, int running, bool more)
{
    internal readonly int Size = size, Gap = gap, Tools = tools, Pins = pins, Running = running;
    internal readonly bool More = more;

    /// <summary>
    /// 逐级自适应容量计算（D2）：
    /// 1) 原尺寸与原间距放得下 → 原样显示；
    /// 2) 先将间距缩至不低于 min(gap, 4) → 保持原图标尺寸；
    /// 3) 再按比例缩小图标至不低于 minimum（去掉旧的最多缩 8 限制）；
    /// 4) 缩到下限仍放不下 → 预留 1 格给叠放入口并进入溢出。
    /// </summary>
    internal static DockLayout Fit(double width, int size, int minimum, int gap, int tools, int pins, int running)
    {
        int total = tools + pins + running;
        if (total == 0) return new(size, gap, tools, pins, running, false);

        // 1) 原样放得下
        if (total * size + (total - 1) * gap <= width)
            return new(size, gap, tools, pins, running, false);

        // 2) 先缩间距（最低缩至 min(gap, 4)）
        int minGap = Math.Min(gap, 4);
        if (total > 1 && total * size + (total - 1) * minGap <= width)
        {
            int fitGap = (int)Math.Floor((width - total * size) / (total - 1));
            fitGap = Math.Max(minGap, Math.Min(gap, fitGap));
            return new(size, fitGap, tools, pins, running, false);
        }

        // 3) 间距到位后按比例缩小图标，直到 minimum（不再限制最多只缩 8）
        int floor = Math.Min(size, minimum);
        int fitSize = (int)Math.Floor((width + minGap) / total) - minGap;
        if (fitSize >= floor)
            return new(Math.Min(fitSize, size), minGap, tools, pins, running, false);

        // 4) 缩到下限仍装不下 → 预留 1 格给溢出入口
        int capacity = (int)Math.Floor((width + minGap) / (floor + minGap));
        int visibleTools = Math.Min(tools, Math.Max(0, capacity - 1));
        int slots = Math.Max(0, capacity - visibleTools - 1);
        int visiblePins = Math.Min(slots, pins);
        return new(floor, minGap, visibleTools, visiblePins, slots - visiblePins, true);
    }

    /// <summary>
    /// 主栏水平定位（D1）：空间足够时绝对居中；右缘挤到状态区时整体向左让位；左边距兜底。
    /// </summary>
    internal static double AnchorLeft(double screenWidth, double dockWidth, double rightReserved, double leftMargin = 12)
    {
        double centered = (screenWidth - dockWidth) / 2;
        double maxLeft = screenWidth - Math.Max(leftMargin, rightReserved) - dockWidth;
        return Math.Max(leftMargin, Math.Min(centered, maxLeft));
    }

    /// <summary>收起优先级候选项（D4）。</summary>
    internal readonly struct SlotCandidate(int index, bool isPin, bool isGroup, bool isRunning, bool isForeground, long lastUsed)
    {
        internal readonly int Index = index;
        internal readonly bool IsPin = isPin;
        internal readonly bool IsGroup = isGroup;
        internal readonly bool IsRunning = isRunning;
        internal readonly bool IsForeground = isForeground;
        internal readonly long LastUsed = lastUsed;
    }

    /// <summary>
    /// D4 智能收起优先级：从总候选中选出最多 capacity 个留在主栏（返回留存索引集合），其余收进叠放图标。
    /// 保留优先级（高→低）：当前前台应用 &gt; 文件夹 &gt; 运行中应用 &gt; 最近用过的固定项 &gt; 未运行且最久未用的固定项。
    /// </summary>
    internal static System.Collections.Generic.HashSet<int> PickVisible(
        System.Collections.Generic.IReadOnlyList<SlotCandidate> candidates, int capacity)
    {
        var kept = new System.Collections.Generic.HashSet<int>();
        if (capacity <= 0 || candidates.Count == 0) return kept;
        if (candidates.Count <= capacity)
        {
            for (int i = 0; i < candidates.Count; i++) kept.Add(candidates[i].Index);
            return kept;
        }

        var ordered = new System.Collections.Generic.List<SlotCandidate>(candidates);
        ordered.Sort((a, b) =>
        {
            int rankA = KeepRank(a), rankB = KeepRank(b);
            if (rankA != rankB) return rankA.CompareTo(rankB);
            if (a.LastUsed != b.LastUsed) return b.LastUsed.CompareTo(a.LastUsed);
            return a.Index.CompareTo(b.Index);
        });
        for (int i = 0; i < capacity; i++) kept.Add(ordered[i].Index);
        return kept;
    }

    private static int KeepRank(SlotCandidate c)
    {
        if (c.IsForeground) return 0; // 当前前台所属应用永不先收
        if (c.IsGroup) return 1;      // 文件夹永不先收
        if (c.IsRunning && !c.IsPin) return 2; // 未固定运行中应用优先露出
        if (c.IsRunning && c.IsPin) return 3;  // 已固定运行中应用次之
        return 4;                              // 已固定未运行：按最近使用时间降序，最久未用最先收起
    }
}

/// <summary>图标入场/退场/重排过渡曲线与动态槽位宽度计算（纯函数，供 DockPanel 与单测共用）。</summary>
internal static class DockTransitionMath
{
    internal static double Clamp01(double value) => value < 0 ? 0 : value > 1 ? 1 : value;

    internal static double EaseOutCubic(double t)
    {
        double u = 1.0 - Clamp01(t);
        return 1.0 - u * u * u;
    }

    /// <summary>按各槽位权重（0..1）计算整排总宽度；全为 1 时与 N*(size+gap)-gap 完全一致。</summary>
    internal static double PanelWidth(System.Collections.Generic.IReadOnlyList<double> slotFactors, double baseSize, double spacing)
    {
        double sum = 0;
        for (int i = 0; i < slotFactors.Count; i++)
            if (slotFactors[i] > 0) sum += slotFactors[i];
        if (sum <= 0) return 0;
        return Math.Max(0, sum * (baseSize + spacing) - spacing * Math.Min(1.0, sum));
    }

    /// <summary>退场曲线：前 65% 先柔和缩小并淡出，15%~100% 平滑收拢槽位，避免与邻图标重叠。</summary>
    internal static (double Slot, double Scale, double Opacity) EvalExit(double progress, double startSlot, double startOpacity)
    {
        double p = Clamp01(progress);
        double visual = EaseOutCubic(p / 0.65);
        double slotEase = p <= 0.15 ? 0 : EaseOutCubic((p - 0.15) / 0.85);
        return (
            Math.Max(0, startSlot * (1.0 - slotEase)),
            1.0 - 0.65 * visual,
            Math.Max(0, startOpacity * (1.0 - visual)));
    }

    /// <summary>入场曲线：前 78% 平滑腾出空位，18%~100% 柔和放大并淡入。</summary>
    internal static (double Slot, double Scale, double Opacity) EvalEnter(double progress, double startSlot, double targetOpacity)
    {
        double p = Clamp01(progress);
        double slotEase = EaseOutCubic(p / 0.78);
        double visual = p <= 0.18 ? 0 : EaseOutCubic((p - 0.18) / 0.82);
        return (
            startSlot + (1.0 - startSlot) * slotEase,
            0.45 + 0.55 * visual,
            Math.Max(0, targetOpacity * visual));
    }

    /// <summary>重排滑移：从旧横坐标差值平滑归零。</summary>
    internal static double EvalSlide(double progress, double startDx) =>
        startDx * (1.0 - EaseOutCubic(progress));
}
