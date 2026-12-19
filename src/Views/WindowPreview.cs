using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TuckDock.Models;
using TuckDock.Services;
using static TuckDock.Services.Strings;

namespace TuckDock.Views;

internal sealed class WindowPreview : Window
{
    private readonly DockWindow _dock;
    private readonly Border _anchor;
    private readonly List<AppWindow> _windows;
    private readonly List<WindowThumbnail> _thumbnails = new();
    private readonly List<(FrameworkElement Slot, AppWindow Source)> _slots = new();
    private readonly WrapPanel _cards = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private readonly DispatcherTimer _peekTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private readonly TextBlock _pages = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly int _pageSize;
    private readonly bool _list;
    private readonly double _cardWidth, _cardHeight;
    private int _page, _away, _peekAway;
    private AppWindow? _peekCandidate, _peekActive;
    private Window? _peekOverlay;
    private WindowThumbnail? _peekThumb;
    private OutsideClickMonitor? _outside;
    internal int ThumbnailCount => _thumbnails.Count;
    internal bool PeekVisible => _peekOverlay?.IsVisible == true && _peekThumb != null;
    internal bool AnchoredAt(Border tile) => _anchor == tile;
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int style);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr region);

    internal WindowPreview(DockWindow dock, Border anchor, List<AppWindow> windows, bool hover)
    {
        _dock = dock;
        _anchor = anchor;
        _windows = windows;
        _list = dock.Settings.ListOnly;
        Owner = dock;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(239, 244, 252));
        Foreground = new SolidColorBrush(Color.FromRgb(32, 49, 74));
        var root = new StackPanel { Margin = new Thickness(10) };
        Content = root;
        var screen = SystemParameters.PrimaryScreenWidth;
        var pos = dock.PointFromScreen(anchor.PointToScreen(new Point(anchor.ActualWidth / 2, 0)));
        double bottom = dock.Top + pos.Y - 18;
        _cardWidth = Math.Min(_list ? 346 : 220, screen - 36);
        _cardHeight = _list ? 50 : 160;
        int columns = _list ? 1 : Math.Max(1, Math.Min(windows.Count, Math.Min(4, (int)((screen - 36) / _cardWidth))));
        int rows = Math.Max(1, Math.Min((int)Math.Ceiling((double)windows.Count / columns), (int)((bottom - 64) / _cardHeight)));
        _pageSize = rows * columns;
        Width = columns * _cardWidth + 20;
        Height = rows * _cardHeight + 20;
        Left = Math.Max(6, Math.Min(screen - Width - 6, dock.Left + pos.X - Width / 2));
        Top = Math.Max(0, bottom - Height);
        root.Children.Add(_cards);
        if (windows.Count > _pageSize)
        {
            Height += 36;
            Top = Math.Max(0, bottom - Height);
            _cards.Height = rows * _cardHeight;
            var nav = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            void Arrow(string label, int step)
            {
                var arrow = new Button { Content = label, Width = 34, Margin = new Thickness(6, 4, 6, 0) };
                arrow.Click += (_, _) => {
                    _page = Math.Max(0, Math.Min((_windows.Count - 1) / _pageSize, _page + step));
                    BuildPage();
                };
                nav.Children.Add(arrow);
            }
            Arrow("‹", -1);
            nav.Children.Add(_pages);
            Arrow("›", 1);
            root.Children.Add(nav);
        }
        _peekTimer.Tick += (_, _) => {
            _peekTimer.Stop();
            if (_peekCandidate != null && IsHitTestVisible) ShowPeek(_peekCandidate);
        };
        SourceInitialized += (_, _) => {
            DockWindow.PreventActivation(this);
            // 文件夹已经占用本进程的原始鼠标监听，不能覆盖其注册。
            if (Window.GetWindow(anchor) == dock)
                _outside = new OutsideClickMonitor(new WindowInteropHelper(this).Handle,
                    new WindowInteropHelper(dock).Handle, Dismiss);
        };
        Loaded += (_, _) => {
            RoundCorners();
            BuildPage();
            FolderWindow.AnimatePanel(this, dock.Settings, true);
            _watch.Start();
        };
        _watch.Tick += (_, _) => {
            if (!_anchor.IsVisible || !_dock.IsVisible || (GetAsyncKeyState(0x1b) & 0x8000) != 0 ||
                _windows.Any(w => !w.Live)) { Dismiss(); return; }
            if (_peekCandidate == null && _peekOverlay != null && ++_peekAway >= 2) ClosePeek();
            if (IsMouseOver || _anchor.IsMouseOver) _away = 0;
            else if (hover && ++_away >= 6) Dismiss();
        };
        PreviewMouseWheel += (_, e) => {
            e.Handled = true;
            ClosePeek();
            dock.Cycle(_windows, e.Delta);
        };
        Closed += (_, _) => { _watch.Stop(); ClosePeek(); _outside?.Dispose(); Release(); };
    }

    private void Dismiss()
    {
        if (!IsHitTestVisible) return;
        IsHitTestVisible = false;
        _watch.Stop();
        ClosePeek();
        _outside?.Dispose();
        Release();
        FolderWindow.AnimatePanel(this, _dock.Settings, false);
    }

    private void ShowPeek(AppWindow win)
    {
        if (_list || !win.Live || _dock.IsPreview) return;
        if (_peekActive == win && PeekVisible) return;
        ClosePeek();
        var overlay = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Background = new SolidColorBrush(Color.FromRgb(24, 34, 52)),
            Left = -32000,
            Top = -32000,
            Width = 1,
            Height = 1,
        };
        overlay.SourceInitialized += (_, _) => {
            IntPtr hwnd = new WindowInteropHelper(overlay).Handle;
            // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT：无焦点、不进 Alt+Tab、点击穿透。
            SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x080000A0);
        };
        overlay.Show();
        int screenW = GetSystemMetrics(0);
        int screenH = GetSystemMetrics(1);
        var thumb = WindowThumbnail.AttachFull(overlay, win, screenW, screenH, framePadding: 2,
            out int x, out int y, out int w, out int h);
        if (thumb == null)
        {
            overlay.Close();
            return;
        }
        IntPtr overlayHwnd = new WindowInteropHelper(overlay).Handle;
        IntPtr dockHwnd = new WindowInteropHelper(_dock).Handle;
        const uint SwpNoActivate = 0x0010, SwpShowWindow = 0x0040;
        // 置于 DockWindow 正后方，确保主栏与缩略图条始终浮在全屏实时预览之上可继续切换。
        SetWindowPos(overlayHwnd, dockHwnd, x, y, w, h, SwpNoActivate | SwpShowWindow);
        _peekOverlay = overlay;
        _peekThumb = thumb;
        _peekActive = win;
        _peekAway = 0;
    }

    private void ClosePeek()
    {
        _peekTimer.Stop();
        _peekActive = null;
        _peekAway = 0;
        _peekThumb?.Dispose();
        _peekThumb = null;
        if (_peekOverlay != null)
        {
            var old = _peekOverlay;
            _peekOverlay = null;
            old.Close();
        }
    }

    private void RoundCorners()
    {
        var size = PointToScreen(new Point(Width, Height)) - PointToScreen(new Point());
        int diameter = (int)(40 * size.X / Width);
        var region = CreateRoundRectRgn(0, 0, (int)size.X + 1, (int)size.Y + 1, diameter, diameter);
        if (region != IntPtr.Zero && SetWindowRgn(new WindowInteropHelper(this).Handle, region, true) == 0)
            DeleteObject(region);
    }

    private void Release()
    {
        foreach (var thumbnail in _thumbnails) thumbnail.Dispose();
        _thumbnails.Clear();
        _slots.Clear();
    }

    private void BuildPage()
    {
        ClosePeek();
        Release();
        _cards.Children.Clear();
        _pages.Text = $"{_page + 1} / {1 + (_windows.Count - 1) / _pageSize}";
        int first = _page * _pageSize;
        for (int i = first; i < Math.Min(first + _pageSize, _windows.Count); i++)
            _cards.Children.Add(Card(_windows[i], i + 1));
        UpdateLayout();
        foreach (var (slot, win) in _slots)
        {
            var thumb = WindowThumbnail.Attach(this, slot, win);
            if (thumb != null) _thumbnails.Add(thumb);
        }
    }

    private Border Card(AppWindow win, int number)
    {
        var grid = new Grid();
        var card = new Border { Width = _cardWidth - 8, Height = _cardHeight - 8, Margin = new Thickness(4),
            Background = Brushes.White, CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand, Child = grid };
        var icon = new Viewbox { Width = 20, Height = 20, Margin = new Thickness(10, 0, 6, 0),
            Child = DockWindow.Artwork(new DockItem { Path = win.Path }) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Height = 40 };
        row.Children.Add(icon);
        string title = _windows.Count > 1 ? $"{number} · {win.Title}" : win.Title;
        row.Children.Add(new TextBlock { Text = title, ToolTip = win.Title,
            TextTrimming = TextTrimming.CharacterEllipsis, Width = _cardWidth - 90, VerticalAlignment = VerticalAlignment.Center });
        grid.Children.Add(row);
        var close = new Button { Content = "×", FontSize = 17, Width = 28, Height = 28, Margin = new Thickness(0, 6, 6, 0),
            BorderThickness = new Thickness(0), Background = Brushes.AliceBlue, Foreground = Foreground,
            ToolTip = L("关闭此窗口", "Close this window"), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top };
        close.Click += (_, _) => { ClosePeek(); win.RequestClose(); };
        grid.Children.Add(close);
        if (!_list)
        {
            var slot = new Border { Background = Brushes.AliceBlue, CornerRadius = new CornerRadius(6),
                Margin = new Thickness(9, 40, 9, 9), Child = new TextBlock { Text = L("暂无预览", "Preview unavailable"),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center } };
            grid.Children.Add(slot);
            _slots.Add((slot, win));
        }
        card.MouseEnter += (_, _) => {
            card.Background = Brushes.LightCyan;
            if (!_list)
            {
                _peekCandidate = win;
                _peekAway = 0;
                if (PeekVisible) ShowPeek(win);
                else { _peekTimer.Stop(); _peekTimer.Start(); }
            }
        };
        card.MouseLeave += (_, _) => {
            card.Background = Brushes.White;
            if (_peekCandidate == win)
            {
                _peekCandidate = null;
                _peekTimer.Stop();
            }
        };
        card.MouseLeftButtonUp += (_, e) => {
            if (close.IsMouseOver) return;
            e.Handled = true;
            ClosePeek();
            Close();
            _dock.ActivateWindow(win, win.Title, _anchor, toggle: false);
        };
        return card;
    }
}
