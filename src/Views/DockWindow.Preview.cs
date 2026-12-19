using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using TuckDock.Models;
using TuckDock.Services;

namespace TuckDock.Views;

public partial class DockWindow
{
    private ForegroundTracker? _foreground;
    private readonly DispatcherTimer _dwell = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private Border? _candidate;
    private string _candidatePath = "";
    private WindowPreview? _previewPanel;
    internal IntPtr PreviewHandle => _previewPanel == null ? IntPtr.Zero : new WindowInteropHelper(_previewPanel).Handle;
    private (string Path, long Time, List<AppWindow> Windows)? _wheel;

    private void BindWindows(Border tile, DockItem item)
    {
        if (item.IsGroup) return;
        tile.MouseEnter += (_, _) => {
            if (Editing || Mouse.LeftButton == MouseButtonState.Pressed) return;
            string path = AppPath(item);
            if (!ShortcutExport.IsAppKey(path)) return;
            _dwell.Stop();
            _candidate = tile;
            _candidatePath = path;
            _dwell.Start();
        };
        tile.MouseLeave += (_, _) => { if (_candidate == tile) CancelDwell(); };
        tile.PreviewMouseDown += (_, _) => ClosePreview();
        tile.Unloaded += (_, _) => {
            if (_candidate == tile) CancelDwell();
            if (_previewPanel?.AnchoredAt(tile) == true) ClosePreview();
        };
        tile.MouseWheel += (_, e) => {
            if (!Settings.AutoOverflow || Window.GetWindow(tile) != this || Editing) return;
            string path = AppPath(item);
            if (!ShortcutExport.IsAppKey(path)) return;
            long now = _launchTime.ElapsedMilliseconds;
            if (_wheel is not { } batch || batch.Path != path || now - batch.Time > 300)
                _wheel = (path, now, WindowsFor(path));
            e.Handled = Cycle(_wheel.Value.Windows, e.Delta);
        };
    }

    private static List<AppWindow> WindowsFor(string path) =>
        AppWindow.Read().Where(w => w.Matches(path)).ToList();

    private void CancelDwell()
    {
        _dwell.Stop();
        _candidate = null;
    }

    private void HoverWindows()
    {
        var tile = _candidate;
        CancelDwell();
        if (tile?.IsVisible != true || Editing || _appCenter != null || Mouse.LeftButton == MouseButtonState.Pressed ||
            (_folder != null && Window.GetWindow(tile) == this) ||
            _previewPanel?.AnchoredAt(tile) == true) return;
        var windows = WindowsFor(_candidatePath);
        if (windows.Count >= 1) ShowWindows(tile, windows, true);
    }

    internal void ClosePreview()
    {
        CancelDwell();
        _previewPanel?.Close();
    }

    private void ShowWindows(Border tile, List<AppWindow> windows, bool hover)
    {
        ClosePreview();
        if (!tile.IsVisible || (!hover && Window.GetWindow(tile) != this)) tile = _frame;
        ToolTipService.SetIsEnabled(tile, false);
        _previewPanel = new WindowPreview(this, tile, windows, hover);
        _previewPanel.Closed += (_, _) => {
            ToolTipService.SetIsEnabled(tile, true);
            _previewPanel = null;
        };
        _previewPanel.Show();
    }

    internal bool Cycle(List<AppWindow> windows, int delta)
    {
        // 前台切换会改变枚举顺序，使用稳定顺序才能轮到第三个窗口。
        var handles = windows.Where(w => w.Live).Select(w => w.Handle).OrderBy(h => h.ToInt64()).ToArray();
        var next = WindowHistory.Step(handles, AppWindow.Foreground, delta);
        if (next == IntPtr.Zero) return false;
        ClosePreview();
        var win = windows.First(w => w.Handle == next);
        ActivateWindow(win, win.Title, _frame, toggle: false);
        return true;
    }
}
