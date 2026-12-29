using System;
using System.Runtime.InteropServices;

namespace TuckDock.Services;

// 接收前台切换与顶层窗口显示/隐藏/销毁通知，避免依赖 2 秒轮询。回调在创建钩子的 UI 线程运行。
internal sealed class ForegroundTracker : IDisposable
{
    private delegate void Changed(IntPtr hook, uint kind, IntPtr window, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module,
        Changed callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    private readonly Changed _fgCallback;
    private readonly Changed _winCallback;
    private readonly IntPtr _fgHook;
    private readonly IntPtr _winHook;
    internal readonly WindowHistory History = new();
    internal event Action? WindowsChanged;
    internal event Action<IntPtr>? ForegroundChanged;

    internal ForegroundTracker()
    {
        const uint skipOwnProcess = 2;
        _fgCallback = (_, kind, window, obj, child, _, _) => {
            History.Visit(window);
            ForegroundChanged?.Invoke(window);
            if (WindowSyncPolicy.ShouldNotifyWindowEvent(kind, window, obj, child, false, false))
                WindowsChanged?.Invoke();
        };
        _winCallback = (_, kind, window, obj, child, _, _) => {
            if (obj != 0 || child != 0 || window == IntPtr.Zero) return;
            bool childOrOwned = false, tool = false;
            if (kind != WindowSyncPolicy.EventObjectDestroy)
            {
                childOrOwned = (GetWindowLong(window, -16) & 0x40000000) != 0 || GetWindow(window, 4) != IntPtr.Zero;
                tool = (GetWindowLong(window, -20) & 0x80) != 0;
            }
            if (WindowSyncPolicy.ShouldNotifyWindowEvent(kind, window, obj, child, childOrOwned, tool))
                WindowsChanged?.Invoke();
        };
        _fgHook = SetWinEventHook(
            WindowSyncPolicy.EventSystemForeground, WindowSyncPolicy.EventSystemForeground,
            IntPtr.Zero, _fgCallback, 0, 0, skipOwnProcess);
        _winHook = SetWinEventHook(
            WindowSyncPolicy.EventObjectDestroy, WindowSyncPolicy.EventObjectHide,
            IntPtr.Zero, _winCallback, 0, 0, skipOwnProcess);
        History.Visit(AppWindow.Foreground);
    }

    /// <summary>退出时停止接收窗口事件通知。</summary>
    public void Dispose()
    {
        if (_fgHook != IntPtr.Zero) UnhookWinEvent(_fgHook);
        if (_winHook != IntPtr.Zero) UnhookWinEvent(_winHook);
        GC.KeepAlive(_fgCallback);
        GC.KeepAlive(_winCallback);
    }
}
