using System;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TuckDock.Views;

public partial class DockWindow
{
    // WPF 的 ContextMenu 依赖“窗口失活”来关闭；Dock 窗口是 WS_EX_NOACTIVATE（从不激活），
    // 所以点击桌面/任务栏/别的程序时菜单不会自动收起。这里在菜单打开期间轮询鼠标按键，
    // 一旦在“别的进程的窗口”上按下鼠标，就主动关掉菜单。
    private DispatcherTimer? _menuWatch;
    private bool _menuButtonDown;

    private void BeginMenuWatch(ContextMenu menu)
    {
        EndMenuWatch();
        _menuButtonDown = IsAnyMenuButtonDown();
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(35) };
        timer.Tick += (_, _) =>
        {
            if (!menu.IsOpen)
            {
                timer.Stop();
                return;
            }
            bool down = IsAnyMenuButtonDown();
            if (down && !_menuButtonDown && CursorOverForeignProcess()) menu.IsOpen = false;
            _menuButtonDown = down;
        };
        timer.Start();
        _menuWatch = timer;
    }

    private void EndMenuWatch()
    {
        if (_menuWatch == null) return;
        _menuWatch.Stop();
        _menuWatch = null;
    }

    private static bool IsAnyMenuButtonDown() =>
        (MenuGetAsyncKeyState(0x01) & 0x8000) != 0 || // 左键
        (MenuGetAsyncKeyState(0x02) & 0x8000) != 0 || // 右键
        (MenuGetAsyncKeyState(0x04) & 0x8000) != 0 || // 中键
        (MenuGetAsyncKeyState(0x05) & 0x8000) != 0 ||
        (MenuGetAsyncKeyState(0x06) & 0x8000) != 0;

    private static bool CursorOverForeignProcess()
    {
        if (!MenuGetCursorPos(out MenuPoint point)) return false;
        IntPtr hwnd = MenuWindowFromPoint(point);
        if (hwnd == IntPtr.Zero) return false;
        MenuGetWindowThreadProcessId(hwnd, out uint pid);
        return pid != 0 && pid != (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MenuPoint
    {
        public int X, Y;
    }

    [DllImport("user32.dll", EntryPoint = "GetCursorPos")]
    private static extern bool MenuGetCursorPos(out MenuPoint point);

    [DllImport("user32.dll", EntryPoint = "WindowFromPoint")]
    private static extern IntPtr MenuWindowFromPoint(MenuPoint point);

    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
    private static extern uint MenuGetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
    private static extern short MenuGetAsyncKeyState(int vk);
}
