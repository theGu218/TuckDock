using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TuckDock.Services;
using static TuckDock.Services.NativeMethods;

namespace TuckDock.Views;

public class AutoHideController : IDisposable
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private readonly DockAvoidance _policy = new();
    private readonly Window _window;
    private readonly DispatcherTimer _timer;
    private bool _expanded = true;
    private bool _disposed;
    private bool _manual;
    private bool _overWindow;
    private bool _lastFullScreen;
    private long _peekUntil;

    public int IdleHideMs { get; set; } = 60_000;
    public bool RightAligned { get; set; }
    /// <summary>主栏右侧为状态区预留的避让宽度（逻辑像素）。居中放不下时主栏向左让位。</summary>
    internal double RightReserved { get; set; }
    public bool AboveTaskbar { get; set; }
    public bool Suspended { get; set; }
    public bool Enabled { get; set; } = true;
    internal AppSettings? Preferences { get; set; }
    internal DockMotion? Motion { get; set; }
    internal bool Smart { get; set; }
    public bool IsExpanded => _expanded;
    internal bool IsFullScreen => _lastFullScreen;
    internal bool IsPeeking => _peekUntil > 0 && Clock.ElapsedMilliseconds < _peekUntil;
    public event Action? Expanded;
    public Func<bool>? ContactOverride { get; set; }
    /// <summary>当前是否存在未查看的新消息闪烁提醒，用于探头到期与提前收敛。</summary>
    internal Func<bool>? HasFlashAlert { get; set; }
    /// <summary>展开/收起状态或全屏状态变化时通知，供底边呼吸光条同步显隐。</summary>
    internal Action? OnAlertStateChanged { get; set; }
    /// <summary>当全局鼠标坐标确认已离开 Dock 区域时触发，清理可能因漏收 MouseLeave 而粘滞的悬停态。</summary>
    internal Action? OnPointerOutside { get; set; }
    /// <summary>窗口从隐藏状态展开并显示到屏幕第一帧前触发，供状态栏等提前刷新实时内容。</summary>
    internal Action? OnBeforeShow { get; set; }
    /// <summary>当前栏位是否浮在普通/最大化应用窗口上方发生变化时通知（供“覆盖窗口显示胶囊底板”开关使用）。</summary>
    internal Action<bool>? OnWindowOverlapChanged { get; set; }
    internal bool IsOverWindow => _overWindow;

    private void UpdateOverlap(bool overlapping)
    {
        if (_overWindow == overlapping) return;
        _overWindow = overlapping;
        OnWindowOverlapChanged?.Invoke(overlapping);
    }

    public AutoHideController(Window window)
    {
        _window = window;
        _policy.Reset(Clock.ElapsedMilliseconds);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
    }

    public void Expand(bool playEntrance = true)
    {
        _manual = false;
        if (_expanded && _window.IsVisible) return;
        _expanded = true;
        _policy.Reset(Clock.ElapsedMilliseconds);
        _window.BeginAnimation(Window.OpacityProperty, null);
        _window.BeginAnimation(Window.TopProperty, null);
        if (!playEntrance) Motion?.Stop();
        OnBeforeShow?.Invoke();
        if (!_window.IsVisible) _window.Show();
        PositionAtBottom();
        if (playEntrance)
        {
            Animate(true);
            Expanded?.Invoke();
        }
        OnAlertStateChanged?.Invoke();
    }

    /// <summary>Dock 自动隐藏时因新消息触发短暂停头：非全屏状态下平滑滑出停留约 2.6 秒，期间鼠标滑入即由常规悬停接管。</summary>
    internal bool TriggerPeek(int durationMs = FlashAlertPolicy.DefaultPeekMs)
    {
        if (_disposed || Suspended || !_window.IsLoaded || !Enabled || _manual || _expanded || _lastFullScreen)
            return false;
        _peekUntil = Clock.ElapsedMilliseconds + Math.Max(400, durationMs);
        Expand(playEntrance: true);
        return true;
    }

    internal void CancelPeek() => _peekUntil = 0;

    public void Collapse()
    {
        _peekUntil = 0;
        _manual = true;
        Hide(false);
    }

    private void Hide(bool animate)
    {
        if (!_expanded) return;
        _expanded = false;
        if (animate) Animate(false);
        else { Motion?.Stop(); _window.Hide(); }
        OnAlertStateChanged?.Invoke();
    }

    internal void FinishMotion()
    {
        if (Motion?.Active != true) return;
        Motion.Stop();
        if (!_expanded) _window.Hide();
    }

    private void Animate(bool entering)
    {
        if (Motion != null && Preferences != null)
        {
            Motion.Play(Preferences, entering, () => {
                if (!_expanded && !_disposed) _window.Hide();
                if (entering) _policy.Reset(Clock.ElapsedMilliseconds);
            });
            return;
        }
        int effect = Preferences == null ? 1 : entering ? Preferences.RevealEffect : Preferences.HideEffect;
        if (effect == 3 || Preferences?.Motion == false || !SystemParameters.ClientAreaAnimation || _window.Opacity == 0)
        {
            if (!entering) _window.Hide();
            return;
        }
        var duration = TimeSpan.FromMilliseconds((entering ? 180 : 150) * 100.0 / (Preferences?.Speed ?? 100));
        var fade = new DoubleAnimation(entering ? 0 : _window.Opacity, entering ? _window.Opacity : 0, duration)
            { FillBehavior = FillBehavior.Stop };
        if (!entering) fade.Completed += (_, _) => { if (!_expanded && !_disposed) _window.Hide(); };
        var slide = new DoubleAnimation(_window.Top + (entering ? 8 : 0), _window.Top + (entering ? 0 : 8), duration)
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        if (effect != 2) _window.BeginAnimation(Window.TopProperty, slide);
        _window.BeginAnimation(Window.OpacityProperty, fade);
    }

    public void PositionAtBottom()
    {
        _window.UpdateLayout();
        var screen = ScreenSizeDips();
        var inset = (_window.Content as FrameworkElement)?.Margin.Bottom ?? 0;
        if (RightAligned)
        {
            _window.Left = Math.Max(0, screen.Width - _window.ActualWidth - 10 + inset);
        }
        else
        {
            double visibleWidth = Math.Max(0, _window.ActualWidth - inset * 2);
            double anchor = DockLayout.AnchorLeft(screen.Width, visibleWidth, RightReserved, 12);
            _window.Left = anchor - inset;
        }
        _window.Top = (AboveTaskbar ? SystemParameters.WorkArea.Bottom : screen.Height) - _window.ActualHeight - 10 + inset;
    }

    private void Poll()
    {
        if (_disposed || Suspended || !_window.IsLoaded || !GetCursorPos(out var p)) return;
        var now = Clock.ElapsedMilliseconds;
        int width = GetSystemMetrics(0), height = GetSystemMetrics(1);
        var screen = ScreenSizeDips();
        double dx = width / screen.Width, dy = height / screen.Height;
        var margin = (_window.Content as FrameworkElement)?.Margin ?? new Thickness();
        var area = new AreaRect((int)((_window.Left + margin.Left) * dx), (int)((_window.Top + margin.Top) * dy),
            (int)Math.Ceiling((_window.Left + _window.ActualWidth - margin.Right) * dx),
            (int)Math.Ceiling((_window.Top + _window.ActualHeight - margin.Bottom) * dy));

        if (!Enabled && !_manual)
        {
            Expand(false);
            if (Preferences?.WindowBackdrop == true)
            {
                var (max, ord, _, _) = AppWindow.Coverage(now, area, width, height);
                UpdateOverlap(max || ord);
            }
            else UpdateOverlap(false);
            return;
        }

        bool near = p.X >= area.Left - 10 * dx && p.X < area.Right + 10 * dx && p.X >= 0 && p.X < width;
        bool edge = near && p.Y >= height - (Preferences?.EdgePixels ?? 2) && p.Y < height;
        bool over = near && p.Y >= area.Top - 20 * dy && p.Y < height;
        if (!over && !edge) OnPointerOutside?.Invoke();
        var (maximized, ordinary, any, full) = AppWindow.Coverage(now, area, width, height);
        UpdateOverlap(Preferences?.WindowBackdrop == true && (maximized || ordinary));
        bool covered = DockAvoidance.Dodge(Preferences, Smart, maximized, ordinary, any);
        full &= Preferences?.BlockFullScreen != false;
        bool fullChanged = _lastFullScreen != full;
        _lastFullScreen = full;
        over &= Preferences?.KeepHover != false;
        if (over || full) _peekUntil = 0;
        bool hasAlert = HasFlashAlert?.Invoke() == true;
        bool wasPeeking = _peekUntil > 0;
        bool peeking = FlashAlertPolicy.ShouldKeepPeekAlive(now, _peekUntil, full, _manual, hasAlert);
        int delay = DockAvoidance.DelayFor(Preferences, any, Smart ? 800 : IdleHideMs);
        if (wasPeeking && !peeking)
        {
            _peekUntil = 0;
            if (!over && !edge) _policy.Expire(now, delay);
        }
        bool busy = ContactOverride?.Invoke() == true || peeking;
        bool show = _policy.Show(now, _expanded, edge, over, busy,
            _manual || covered, full, delay, Preferences?.EdgeMs ?? 150);
        if (!_expanded && Motion?.Active == true && over && !full) show = true;
        if (show) Expand(); else if (full || Motion?.Active != true) Hide(!full);
        if (fullChanged) OnAlertStateChanged?.Invoke();
    }

    private Size ScreenSizeDips()
    {
        int physicalW = GetSystemMetrics(SM_CXSCREEN);
        int physicalH = GetSystemMetrics(SM_CYSCREEN);

        PresentationSource? source = PresentationSource.FromVisual(_window);
        if (source?.CompositionTarget is not null)
        {
            Matrix fromDevice = source.CompositionTarget.TransformFromDevice;
            Point topLeft = fromDevice.Transform(new Point(0, 0));
            Point bottomRight = fromDevice.Transform(new Point(physicalW, physicalH));
            return new Size(bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
        }

        return new Size(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Motion?.Stop();
        _timer.Stop();
    }

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

}
