namespace TuckDock.Services;

/// <summary>使用物理屏幕坐标与单调毫秒时钟。主栏和状态区各自记录触底、停留时间。</summary>
internal sealed class DockAvoidance
{
    private long? _edgeSince;
    private long _contact;
    internal void Reset(long now) { _edgeSince = null; _contact = now; }

    internal static bool Overlaps(AreaRect a, AreaRect b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    /// <summary>
    /// 排除工具窗（WS_EX_TOOLWINDOW）、点击穿透覆盖层（WS_EX_TRANSPARENT，如屏幕共享红框/桌面歌词/录屏框）
    /// 以及完全不可见的零透明度分层窗，避免误判为实体应用窗口遮挡 Dock。
    /// </summary>
    internal static bool IsIgnoredOverlay(int exStyle, bool hasLayeredAlpha, byte layeredAlpha)
    {
        const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExLayered = 0x80000;
        if ((exStyle & (WsExToolWindow | WsExTransparent)) != 0) return true;
        if ((exStyle & WsExLayered) != 0 && hasLayeredAlpha && layeredAlpha == 0) return true;
        return false;
    }

    internal static bool FullScreen(AreaRect r, int width, int height, bool zoomed, bool caption) =>
        r.Left <= 0 && r.Top <= 0 && r.Right >= width && r.Bottom >= height && !zoomed && !caption;

    /// <summary>兼容自绘标题栏应用（Electron/Chrome 等 F11 全屏仍带 WS_CAPTION 但客户区铺满整屏）。</summary>
    internal static bool FullScreen(AreaRect r, int clientHeight, int width, int height, bool zoomed, bool caption) =>
        r.Left <= 0 && r.Top <= 0 && r.Right >= width && r.Bottom >= height && !zoomed && (!caption || clientHeight >= height);

    internal static bool Dodge(AppSettings? p, bool smart, bool maximized, bool ordinary, bool any) =>
        !smart || (maximized && (p?.DodgeMaximized ?? true)) || (ordinary && (p?.DodgeWindows ?? true))
        || (!any && p?.KeepDesktop == false);

    /// <summary>有窗口时快收（IdleMs），纯桌面无窗口时慢收（DesktopIdleMs）。</summary>
    internal static int DelayFor(AppSettings? p, bool anyWindow, int fallbackIdleMs)
    {
        int fast = p?.IdleMs ?? fallbackIdleMs;
        if (anyWindow) return fast;
        int slow = p?.DesktopIdleMs ?? 6000;
        return System.Math.Max(fast, slow);
    }

    /// <summary>根据栏位锚定在屏幕顶部还是底部，计算全局鼠标是否触发边缘呼出或悬停保持。</summary>
    internal static (bool Edge, bool Over) PointerContact(
        bool topAnchored, int px, int py, AreaRect area, int screenWidth, int screenHeight,
        int edgePixels, double dx, double dy)
    {
        if (topAnchored)
        {
            bool inX = px >= 0 && px < screenWidth;
            bool topEdge = inX && py >= 0 && py < edgePixels;
            bool topOver = inX && py >= 0 && py < area.Bottom + 16 * dy;
            return (topEdge, topOver);
        }
        bool near = px >= area.Left - 10 * dx && px < area.Right + 10 * dx && px >= 0 && px < screenWidth;
        bool bottomEdge = near && py >= screenHeight - edgePixels && py < screenHeight;
        bool bottomOver = near && py >= area.Top - 20 * dy && py < screenHeight;
        return (bottomEdge, bottomOver);
    }

    internal bool Show(long now, bool expanded, bool edge, bool over, bool busy,
        bool shouldHide, bool fullScreen, int delay, int dwell = 150)
    {
        if (fullScreen) { Reset(now); return false; }
        if (!shouldHide || busy) { Reset(now); return true; }
        if (!edge) _edgeSince = null;
        else _edgeSince ??= now;
        if (!expanded) return _edgeSince.HasValue && now - _edgeSince.Value >= dwell;
        if (over || edge) _contact = now;
        return now - _contact < delay;
    }
}
