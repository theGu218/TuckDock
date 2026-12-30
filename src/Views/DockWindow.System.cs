using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TuckDock.Models;
using TuckDock.Services;
using static TuckDock.Services.Strings;

namespace TuckDock.Views;

using System.Windows.Shapes;
using FilePath = System.IO.Path;

public partial class DockWindow
{
    private StatusWindow? _status;
    private DateTime? _until;
    private List<AppWindow> _windows = new();
    private string _signature = "";
    private readonly Dictionary<string, (DateTime Stamp, string Path)> _links = new(StringComparer.OrdinalIgnoreCase);

    private IEnumerable<Border> ToolTiles()
    {
        var logo = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2, Width = 26, Height = 26 };
        for (int i = 0; i < 4; i++)
            logo.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0, 126, 229)), Margin = new Thickness(.85) });
        if (Settings.Start) yield return ButtonTile(logo, L("开始", "Start"),
            () => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => ShellActions.OpenStartMenu())));
        if (Settings.Search)
        {
            var search = Glyph("\uE721");
            search.Foreground = IconInk;
            if (IconInk != Brushes.White) search.Effect = null;
            yield return ButtonTile(search, L("Windows 搜索", "Windows Search"),
                () => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => ShellActions.Keys(0x5b, 0x53))));
        }
        if (Settings.ShowDesktopToggle) yield return VisibilityButton(false);
        if (Settings.ShowTaskbarToggle) yield return VisibilityButton(true);
        var dots = new System.Windows.Controls.Primitives.UniformGrid { Rows = 3, Columns = 3, Width = 26, Height = 26 };
        for (int i = 0; i < 9; i++)
            dots.Children.Add(new Border { Background = IconInk, Margin = new Thickness(1.5), CornerRadius = new CornerRadius(2) });
        var center = ButtonTile(dots, L("应用中心", "App Center"), ToggleCenter);
        center.Name = "AppCenter";
        yield return center;
    }

    private void Extras()
    {
        if (Settings.Status)
        {
            _status ??= new StatusWindow(this);
            _status.Apply(_preview);
        }
        else { _status?.Close(); _status = null; }
        MaxWidth = AvailableWidth();
        ApplyGlass(this, AutoHide.IsOverWindow);
    }

    internal StatusWindow? StatusPanel => _status;

    private readonly NativeTray _nativeTray = new();

    internal void RevealTray()
    {
        if (!_nativeTray.Toggle())
        {
            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem { Header = L("未找到系统隐藏图标面板", "Tray overflow unavailable"), IsEnabled = false });
            Option(menu, L("临时显示系统任务栏（15 秒）", "Show taskbar for 15 seconds"), RevealTaskbar);
            ShowMenu(menu, (FrameworkElement?)_status ?? _frame);
        }
    }

    private void RevealTaskbar()
    {
        if (!Taskbar.DesiredVisible)
        {
            if (!Taskbar.SetVisible(true, out string error)) { Warn(error); return; }
            _until = DateTime.UtcNow.AddSeconds(15);
            RenderDock();
        }
        else if (_until.HasValue) _until = DateTime.UtcNow.AddSeconds(15);
        ShellActions.Keys(0x5b, 0x42);
    }

    private bool _pendingWindowSync;
    private long _allowHoverRefreshUntil;

    private void ScheduleWindowSync()
    {
        if (_preview || !IsLoaded || !Settings.Running) return;
        // 固定窗口合并防抖（不重置已启动的计时器），防止高频后台事件导致饿死，同时将响应压到 ~90ms。
        if (!_windowDebounce.IsEnabled) _windowDebounce.Start();
    }

    private void FlushPendingWindowSync()
    {
        if (!_pendingWindowSync || _preview || !IsLoaded) return;
        if (_panel.HasPointer || _panel.IsMouseOver || _candidate != null) return;
        _pendingWindowSync = false;
        Tick();
    }

    private void Tick()
    {
        if (_until.HasValue && DateTime.UtcNow >= _until.Value)
        {
            _until = null;
            if (!Taskbar.SetVisible(false, out string error)) Warn(error);
            RenderDock();
        }
        if (_motion.Active || Editing || _folder != null || _appCenter != null || _previewPanel != null || Mouse.LeftButton == MouseButtonState.Pressed)
        {
            if (!_preview && Settings.Running) _pendingWindowSync = true;
            return;
        }
        bool hovering = _panel.HasPointer || _panel.IsMouseOver || _candidate != null;
        bool explicitClose = _launchTime.ElapsedMilliseconds < _allowHoverRefreshUntil;
        if (hovering && !explicitClose && _preview) return;
        if (!Settings.Running && AvailableWidth() == MaxWidth) return;
        if (!_preview && Settings.Running) _windows = AppWindow.Read();
        var paths = _windows.SelectMany(w => w.MatchKeys()).Distinct(StringComparer.OrdinalIgnoreCase);
        string signature = string.Join("|", paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
        bool widthSame = AvailableWidth() == MaxWidth;
        if (signature == _signature && widthSame) { _pendingWindowSync = false; return; }

        HashSet<string>? nextRunningPaths = null;
        bool sameLayoutAndUnpinned = widthSame && Settings.Running && IsSameUnpinnedLayout(out nextRunningPaths);
        var action = WindowSyncPolicy.DecideHoverSync(hovering, explicitClose, _preview, sameLayoutAndUnpinned);
        if (action == HoverSyncAction.Defer)
        {
            _pendingWindowSync = true;
            return;
        }
        _pendingWindowSync = false;
        _signature = signature;
        if (action == HoverSyncAction.DotsOnly && nextRunningPaths != null)
        {
            ApplyPinnedRunningDots(nextRunningPaths);
            return;
        }
        SyncDockAnimated();
    }

    private bool IsSameUnpinnedLayout(out HashSet<string> nextRunningPaths)
    {
        nextRunningPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_overflowPins.Count > 0 || _overflowRunning.Count > 0) return false;
        if (_panel.Children.Count == 0) return false;
        var pinned = new HashSet<string>(_items.Where(i => !i.IsGroup).Select(AppPath), StringComparer.OrdinalIgnoreCase);
        var rawUnpinned = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var win in _windows)
        {
            bool covered = false;
            foreach (var key in win.MatchKeys())
            {
                nextRunningPaths.Add(key);
                if (pinned.Contains(key)) covered = true;
            }
            if (covered) continue;
            string canonical = win.CanonicalKey;
            if (seen.Add(canonical)) rawUnpinned.Add(canonical);
        }
        var nextUnpinned = WindowSyncPolicy.StabilizeRunningOrder(_runningOrder, rawUnpinned);
        var currentRunning = new List<string>();
        foreach (Border tile in _panel.Children)
        {
            if (DockPanel.GetIsExiting(tile)) continue;
            if (tile.Tag is string existingPath) currentRunning.Add(existingPath);
        }
        if (currentRunning.Count != nextUnpinned.Count) return false;
        for (int i = 0; i < nextUnpinned.Count; i++)
        {
            if (!string.Equals(currentRunning[i], nextUnpinned[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private bool AnimateTiles => !_preview && IsLoaded && IsVisible && Settings.Motion && SystemParameters.ClientAreaAnimation;

    private void ApplyPinnedRunningDots(HashSet<string> nextRunningPaths)
    {
        _runningPaths.Clear();
        foreach (var k in nextRunningPaths) _runningPaths.Add(k);
        bool animate = AnimateTiles;
        foreach (Border tile in _panel.Children)
        {
            if (DockPanel.GetIsExiting(tile) || tile.Tag is not DockItem item || item.IsGroup || item == _more) continue;
            bool running = _runningPaths.Contains(AppPath(item));
            SetTileRunningDot(tile, running, animate, Settings.Speed);
        }
    }

    private static void SetTileRunningDot(Border tile, bool running, bool animate = false, int speed = 100)
    {
        if (tile.Child is not Decorator dec) return;
        double durationMs = (running ? 160.0 : 140.0) * 100.0 / Math.Max(50, speed);
        if (dec.Child is Grid { Name: "RunningIcon" } grid)
        {
            var dot = grid.Children.OfType<Ellipse>().FirstOrDefault();
            if (running)
            {
                if (dot != null && Equals(dot.Tag, "off"))
                {
                    dot.Tag = "on";
                    AnimateDot(dot, show: true, animate ? durationMs : 0);
                }
                return;
            }
            if (!animate || dot == null)
            {
                var surface = grid.Children[0];
                grid.Children.Clear();
                dec.Child = surface;
                return;
            }
            if (Equals(dot.Tag, "off")) return;
            dot.Tag = "off";
            AnimateDot(dot, show: false, durationMs, () => {
                if (!Equals(dot.Tag, "off")) return;
                if (ReferenceEquals(dec.Child, grid) && grid.Children.Count > 0)
                {
                    var surface = grid.Children[0];
                    grid.Children.Clear();
                    dec.Child = surface;
                }
            });
        }
        else if (running && dec.Child is UIElement surface)
        {
            var scale = new ScaleTransform(animate ? 0.4 : 1.0, animate ? 0.4 : 1.0);
            var dot = new Ellipse
            {
                Width = 5, Height = 5, Fill = Brushes.White,
                Stroke = Brushes.SlateGray, StrokeThickness = .6,
                VerticalAlignment = VerticalAlignment.Bottom,
                Opacity = animate ? 0 : 1,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = scale,
                Tag = "on",
            };
            dec.Child = null;
            dec.Child = new Grid { Name = "RunningIcon", Children = { surface, dot } };
            if (animate) AnimateDot(dot, show: true, durationMs);
        }
    }

    private static void AnimateDot(Ellipse dot, bool show, double durationMs, Action? onDone = null)
    {
        if (dot.RenderTransform is not ScaleTransform scale)
        {
            scale = new ScaleTransform(show ? 0.4 : 1.0, show ? 0.4 : 1.0);
            dot.RenderTransformOrigin = new Point(0.5, 0.5);
            dot.RenderTransform = scale;
        }
        if (durationMs <= 0)
        {
            dot.BeginAnimation(UIElement.OpacityProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            dot.Opacity = show ? 1 : 0;
            scale.ScaleX = scale.ScaleY = show ? 1 : 0.4;
            onDone?.Invoke();
            return;
        }
        var dur = TimeSpan.FromMilliseconds(durationMs);
        var ease = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn };
        var fade = new DoubleAnimation(show ? 1 : 0, dur) { EasingFunction = ease };
        var grow = new DoubleAnimation(show ? 1 : 0.35, dur) { EasingFunction = ease };
        if (onDone != null) fade.Completed += (_, _) => onDone();
        dot.BeginAnimation(UIElement.OpacityProperty, fade);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    private void OnTransitionsSettled()
    {
        RecomputeBeforeRunning();
        _panel.BindHover(Settings);
        _panel.InvalidateMeasure();
        _panel.InvalidateArrange();
        _panel.InvalidateVisual();
        UpdateLayout();
        AutoHide.PositionAtBottom();
        ApplyGlass(this, AutoHide.IsOverWindow);
    }

    private void RecomputeBeforeRunning()
    {
        int firstRunning = _panel.Children.Count;
        for (int i = Math.Max(0, _panel.AfterTools); i < _panel.Children.Count; i++)
        {
            if (_panel.Children[i] is Border tile && !DockPanel.GetIsExiting(tile) && tile.Tag is string)
            {
                firstRunning = i;
                break;
            }
        }
        _panel.BeforeRunning = firstRunning;
    }

    private static void RefreshGroupArtwork(Border tile, DockItem group)
    {
        if (tile.Child is not Decorator dec) return;
        UIElement? container = dec.Child is Grid { Name: "RunningIcon" } g ? g.Children[0] : dec.Child;
        if (container is Border surface)
        {
            var fresh = Artwork(group);
            fresh.IsHitTestVisible = false;
            if (fresh is FrameworkElement fe)
            {
                surface.Margin = fe.Margin;
                fe.Margin = new Thickness(0);
            }
            surface.Child = fresh;
        }
    }

    /// <summary>
    /// 增量平滑更新主栏图标（方案 A）：仅对增删/重排的槽位做缩小淡出、放大淡入与平滑合拢，
    /// 保持未变图标原位不销毁不闪烁；布局尺寸变化、预览或关闭动效时回退完整 RenderDock。
    /// </summary>
    private void SyncDockAnimated(bool refreshGroups = false)
    {
        if (!AnimateTiles || _motion.Active || _panel.Children.Count == 0)
        {
            RenderDock();
            return;
        }
        MaxWidth = AvailableWidth();
        var plan = PlanApps();
        if (plan.Layout.Size != _panel.BaseSize || plan.Layout.Gap != _panel.Spacing || plan.Layout.Tools != _panel.AfterTools)
        {
            RenderDock();
            return;
        }

        // 收集当前工具区之后的所有现有槽位与当前横坐标
        var oldTiles = new List<Border>();
        var oldX = new Dictionary<Border, double>();
        var existingPins = new Dictionary<DockItem, Border>();
        var existingRunning = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        Border? existingMore = null;

        for (int i = _panel.AfterTools; i < _panel.Children.Count; i++)
        {
            if (_panel.Children[i] is not Border tile) continue;
            oldTiles.Add(tile);
            bool exiting = DockPanel.GetIsExiting(tile);
            if (!exiting) oldX[tile] = tile.TranslatePoint(new Point(0, 0), _panel).X;
            if (tile.Tag == _more)
            {
                if (!exiting) existingMore = tile;
            }
            else if (tile.Tag is DockItem pinItem)
            {
                if (!existingPins.ContainsKey(pinItem) || !exiting) existingPins[pinItem] = tile;
            }
            else if (tile.Tag is string runPath)
            {
                if (!existingRunning.ContainsKey(runPath) || !exiting) existingRunning[runPath] = tile;
            }
        }

        var desiredLive = new List<Border>();
        var used = new HashSet<Border>();
        var surviving = new List<(Border Tile, double TargetOpacity)>();
        var entering = new List<(Border Tile, double TargetOpacity, double StartSlot)>();

        foreach (var item in plan.VisiblePins)
        {
            double targetOp = item.IsMissing ? .45 : 1.0;
            bool isRun = !item.IsGroup && _runningPaths.Count > 0 && _runningPaths.Contains(AppPath(item));
            if (existingPins.TryGetValue(item, out var reused))
            {
                used.Add(reused);
                reused.ToolTip = item.Name;
                if (refreshGroups && item.IsGroup) RefreshGroupArtwork(reused, item);
                if (!item.IsGroup) SetTileRunningDot(reused, isRun, animate: true, Settings.Speed);
                if (DockPanel.GetIsExiting(reused))
                    entering.Add((reused, targetOp, DockPanel.GetSlotFactor(reused)));
                else if (!_transitions.IsEntering(reused))
                {
                    reused.Opacity = targetOp;
                    surviving.Add((reused, targetOp));
                }
                desiredLive.Add(reused);
            }
            else
            {
                var fresh = PinnedTile(item);
                DockPanel.PrepareTile(fresh);
                DockPanel.SetSlotFactor(fresh, 0);
                fresh.Opacity = 0;
                used.Add(fresh);
                entering.Add((fresh, targetOp, 0));
                desiredLive.Add(fresh);
            }
        }

        foreach (var item in plan.VisibleRunning)
        {
            if (existingRunning.TryGetValue(item.Path, out var reused))
            {
                used.Add(reused);
                if (DockPanel.GetIsExiting(reused))
                    entering.Add((reused, 1.0, DockPanel.GetSlotFactor(reused)));
                else if (!_transitions.IsEntering(reused))
                    surviving.Add((reused, 1.0));
                desiredLive.Add(reused);
            }
            else
            {
                var fresh = RunningTile(item);
                DockPanel.PrepareTile(fresh);
                DockPanel.SetSlotFactor(fresh, 0);
                fresh.Opacity = 0;
                used.Add(fresh);
                entering.Add((fresh, 1.0, 0));
                desiredLive.Add(fresh);
            }
        }

        if (plan.Layout.More)
        {
            var moreTile = BuildMoreTile(plan.OverflowAll, plan.HiddenCount, plan.OverflowHasRunning);
            DockPanel.PrepareTile(moreTile);
            used.Add(moreTile);
            if (existingMore != null)
            {
                // 已有叠放入口时原地替换为刷新后的徽标与 2x2 缩略图，避免跳动。
                used.Add(existingMore);
                int idx = _panel.Children.IndexOf(existingMore);
                if (idx >= 0) _panel.Children[idx] = moreTile;
            }
            else
            {
                DockPanel.SetSlotFactor(moreTile, 0);
                moreTile.Opacity = 0;
                entering.Add((moreTile, 1.0, 0));
            }
            desiredLive.Add(moreTile);
        }
        else if (_folder?.Group == _more)
        {
            _folder.Close();
        }

        // 将已移除/正在退场的旧图标保留在它原本邻接的相对位置，让两侧图标顺着槽位自然合拢。
        var newlyExiting = new List<Border>();
        var targetSequence = new List<Border>(desiredLive);
        for (int i = 0; i < oldTiles.Count; i++)
        {
            var old = oldTiles[i];
            if (used.Contains(old)) continue;
            if (!DockPanel.GetIsExiting(old)) newlyExiting.Add(old);
            int insertAt = targetSequence.Count;
            for (int j = i + 1; j < oldTiles.Count; j++)
            {
                int nextIdx = targetSequence.IndexOf(oldTiles[j]);
                if (nextIdx >= 0) { insertAt = nextIdx; break; }
            }
            targetSequence.Insert(insertAt, old);
        }

        if (newlyExiting.Count > 0) ClosePreview();

        // 最小化同步 Children：未变动的图标不会被移除重建，彻底消除整栏闪动与 Unloaded 抖动。
        for (int i = 0; i < targetSequence.Count; i++)
        {
            int pos = _panel.AfterTools + i;
            var want = targetSequence[i];
            if (pos < _panel.Children.Count && ReferenceEquals(_panel.Children[pos], want)) continue;
            int existingIdx = _panel.Children.IndexOf(want);
            if (existingIdx >= 0) _panel.Children.RemoveAt(existingIdx);
            _panel.Children.Insert(Math.Min(pos, _panel.Children.Count), want);
        }
        while (_panel.Children.Count > _panel.AfterTools + targetSequence.Count)
            _panel.Children.RemoveAt(_panel.Children.Count - 1);

        RecomputeBeforeRunning();
        UpdateLayout();

        foreach (var (tile, targetOp) in surviving)
        {
            if (!oldX.TryGetValue(tile, out double prevX)) continue;
            double nowX = tile.TranslatePoint(new Point(0, 0), _panel).X;
            double dx = prevX - nowX;
            if (Math.Abs(dx) > 1.0) _transitions.TrackSlide(tile, dx, targetOp, Settings.Speed);
        }
        foreach (var tile in newlyExiting)
            _transitions.TrackExit(tile, Settings.Speed);
        foreach (var (tile, targetOp, startSlot) in entering)
            _transitions.TrackEnter(tile, targetOp, Settings.Speed, startSlot);

        _panel.BindHover(Settings);
        _panel.InvalidateVisual();
        AutoHide.PositionAtBottom();
        ApplyGlass(this, AutoHide.IsOverWindow);
    }

    internal string AppPath(DockItem item)
    {
        if (!item.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return ShortcutExport.Resolve(item.Path);
        var stamp = File.GetLastWriteTimeUtc(item.Path);
        if (!_links.TryGetValue(item.Path, out var cached) || cached.Stamp != stamp)
            _links[item.Path] = (stamp, ShortcutExport.Target(item.Path));
        return _links[item.Path].Path;
    }

    private double RightReservedWidth()
    {
        if (!Settings.Status || _status == null || _status.ActualWidth <= 0) return 12;
        double inset = (_status.Content as FrameworkElement)?.Margin.Right ?? 0;
        return Math.Max(12, _status.ActualWidth - inset * 2 + 10 + 16);
    }

    private double AvailableWidth()
    {
        double screen = SystemParameters.PrimaryScreenWidth;
        double right = RightReservedWidth();
        AutoHide.RightReserved = right;
        // D1：不再左右对称双倍扣状态区宽度；只扣左侧留白与右侧状态区占位，挤到时主栏自动向左让位。
        double safe = screen - 12 - right;
        return Math.Max(180, Math.Floor(Math.Min(safe, screen * Settings.WidthPercent / 100)));
    }

    private readonly DockItem _more = new();
    private readonly List<DockItem> _overflowPins = new(), _overflowRunning = new();
    private readonly HashSet<string> _runningPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _runningOrder = new();
    private readonly Dictionary<string, long> _lastUsed = new(StringComparer.OrdinalIgnoreCase);
    private long _useSeq;

    internal void TouchAppUsage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        _lastUsed[path!] = ++_useSeq;
    }

    private AppWindow? ForegroundApp()
    {
        var fg = AppWindow.Foreground;
        if (fg == IntPtr.Zero) return null;
        var win = _windows.FirstOrDefault(w => w.Handle == fg);
        if (win != null)
        {
            foreach (var key in win.MatchKeys()) TouchAppUsage(key);
        }
        return win;
    }

    private readonly struct AppPlan(
        DockLayout layout,
        List<Border> tools,
        List<DockItem> visiblePins,
        List<DockItem> visibleRunning,
        List<DockItem> overflowAll,
        int hiddenCount,
        bool overflowHasRunning)
    {
        internal readonly DockLayout Layout = layout;
        internal readonly List<Border> Tools = tools;
        internal readonly List<DockItem> VisiblePins = visiblePins;
        internal readonly List<DockItem> VisibleRunning = visibleRunning;
        internal readonly List<DockItem> OverflowAll = overflowAll;
        internal readonly int HiddenCount = hiddenCount;
        internal readonly bool OverflowHasRunning = overflowHasRunning;
    }

    private AppPlan PlanApps()
    {
        _runningPaths.Clear();
        var running = new List<DockItem>();
        var rawRunning = new List<string>();
        if (Settings.Running && _windows.Count > 0)
        {
            // 包括暂时不可见的固定项，避免同一应用又出现在运行区。
            var pinned = new HashSet<string>(_items.Where(i => !i.IsGroup).Select(AppPath), StringComparer.OrdinalIgnoreCase);
            var seenRunning = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var win in _windows)
            {
                bool coveredByPin = false;
                foreach (var key in win.MatchKeys())
                {
                    _runningPaths.Add(key);
                    if (pinned.Contains(key)) coveredByPin = true;
                }
                if (coveredByPin) continue;
                string canonical = win.CanonicalKey;
                if (seenRunning.Add(canonical)) rawRunning.Add(canonical);
            }
        }
        var stableRunning = WindowSyncPolicy.StabilizeRunningOrder(_runningOrder, rawRunning);
        _runningOrder.Clear();
        _runningOrder.AddRange(stableRunning);
        foreach (string canonical in stableRunning)
            running.Add(new DockItem { Path = canonical, Name = FilePath.GetFileNameWithoutExtension(canonical) });
        var fgWin = ForegroundApp();
        var tools = ToolTiles().ToList();
        double width = MaxWidth - 2 * (_frame.Margin.Left + _frame.BorderThickness.Left + _panel.Margin.Left);
        var layout = Settings.AutoOverflow
            ? DockLayout.Fit(width, Settings.Size, Settings.MinimumSize, Settings.Gap, tools.Count, _items.Count, running.Count)
            : new DockLayout(Settings.Size, Settings.Gap, tools.Count, _items.Count, running.Count, false);

        _overflowPins.Clear();
        _overflowRunning.Clear();
        var visiblePins = new List<DockItem>();
        var visibleRunning = new List<DockItem>();

        if (!layout.More)
        {
            visiblePins.AddRange(_items);
            visibleRunning.AddRange(running);
            return new AppPlan(layout, tools, visiblePins, visibleRunning, new List<DockItem>(), 0, false);
        }

        // D4：按智能优先级挑出留在主栏的槽位，同时在主栏与叠放图标内严格保留原有顺序。
        int appSlots = layout.Pins + layout.Running;
        var candidates = new List<DockLayout.SlotCandidate>(_items.Count + running.Count);
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            string resolved = item.IsGroup ? "" : AppPath(item);
            bool isRun = !item.IsGroup && _runningPaths.Contains(resolved);
            bool isFg = !item.IsGroup && fgWin != null && fgWin.Matches(resolved);
            long used = !item.IsGroup && _lastUsed.TryGetValue(resolved, out long t) ? t : 0;
            candidates.Add(new DockLayout.SlotCandidate(i, isPin: true, isGroup: item.IsGroup, isRunning: isRun, isForeground: isFg, lastUsed: used));
        }
        for (int j = 0; j < running.Count; j++)
        {
            var item = running[j];
            bool isFg = fgWin != null && fgWin.Matches(item.Path);
            long used = _lastUsed.TryGetValue(item.Path, out long t) ? t : 0;
            candidates.Add(new DockLayout.SlotCandidate(_items.Count + j, isPin: false, isGroup: false, isRunning: true, isForeground: isFg, lastUsed: used));
        }

        var kept = DockLayout.PickVisible(candidates, appSlots);
        for (int i = 0; i < _items.Count; i++)
        {
            if (kept.Contains(i)) visiblePins.Add(_items[i]);
            else _overflowPins.Add(_items[i]);
        }
        for (int j = 0; j < running.Count; j++)
        {
            if (kept.Contains(_items.Count + j)) visibleRunning.Add(running[j]);
            else _overflowRunning.Add(running[j]);
        }

        var overflowAll = new List<DockItem>();
        overflowAll.AddRange(_overflowPins);
        overflowAll.AddRange(_overflowRunning);
        int hiddenCount = (tools.Count - layout.Tools) + overflowAll.Count;
        bool hiddenHasRunning = _overflowRunning.Count > 0 ||
            _overflowPins.Any(p => !p.IsGroup && _runningPaths.Contains(AppPath(p)));
        return new AppPlan(layout, tools, visiblePins, visibleRunning, overflowAll, hiddenCount, hiddenHasRunning);
    }

    private Border BuildMoreTile(List<DockItem> overflowAll, int hiddenCount, bool hiddenHasRunning)
    {
        _more.Name = L($"叠放应用 (+{hiddenCount})", $"More apps (+{hiddenCount})");
        var stackArt = BuildOverflowArtwork(overflowAll, hiddenCount);
        var button = ButtonTile(stackArt, _more.Name, () => ShowFolder(_more));
        button.Name = "MoreApps";
        button.Tag = _more;
        if (hiddenHasRunning) Mark(button);
        return button;
    }

    private void ArrangeApps()
    {
        var plan = PlanApps();
        foreach (var tool in plan.Tools.Take(plan.Layout.Tools)) _panel.Children.Add(tool);
        _panel.AfterTools = plan.Layout.Tools;
        _panel.BaseSize = plan.Layout.Size;
        _panel.Spacing = plan.Layout.Gap;

        foreach (var item in plan.VisiblePins) _panel.Children.Add(PinnedTile(item));
        _panel.BeforeRunning = _panel.Children.Count;
        foreach (var item in plan.VisibleRunning) _panel.Children.Add(RunningTile(item));

        if (!plan.Layout.More)
        {
            if (_folder?.Group == _more) _folder.Close();
            return;
        }

        // D3：用与左侧文件夹同款的 2×2 叠放缩略图 + 角标 +N 替代生硬的「| ⋯」。
        _panel.Children.Add(BuildMoreTile(plan.OverflowAll, plan.HiddenCount, plan.OverflowHasRunning));
    }

    private UIElement BuildOverflowArtwork(List<DockItem> hidden, int count)
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2, Margin = new Thickness(4) };
        foreach (var item in hidden.Take(4)) grid.Children.Add(Artwork(item, mini: true));
        var box = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(95, 244, 248, 255)),
            CornerRadius = new CornerRadius(12),
            Child = grid,
            Margin = new Thickness(2),
        };
        var badgeText = new TextBlock
        {
            Text = "+" + count,
            Foreground = Brushes.White,
            FontSize = 9.5,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var badge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(228, 30, 48, 75)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4, 0, 4, 1),
            MinWidth = 18,
            Height = 15,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -1, -1, 0),
            Child = badgeText,
        };
        return new Grid { Children = { box, badge } };
    }

    private Border PinnedTile(DockItem item)
    {
        var tile = Tile(item, _items);
        if (!item.IsGroup && _runningPaths.Count > 0 && _runningPaths.Contains(AppPath(item))) Mark(tile);
        return tile;
    }

    internal IEnumerable<(DockItem Item, Border Tile)> OverflowTiles()
    {
        foreach (var tool in ToolTiles().Skip(_panel.AfterTools))
        {
            tool.PreviewMouseLeftButtonUp += (_, _) => _folder?.Dismiss();
            yield return (new DockItem { Name = (string)tool.ToolTip }, tool);
        }
        foreach (var item in _overflowPins) yield return (item, PinnedTile(item));
        foreach (var item in _overflowRunning) yield return (item, RunningTile(item, true));
    }

    private Border RunningTile(DockItem item, bool overflow = false)
    {
        var tile = ButtonTile(Artwork(item), item.Name);
        tile.Tag = item.Path;
        BindWindows(tile, item);
        Mark(tile);
        void Open() { _folder?.Dismiss(); OpenApp(item, tile); }
        if (overflow) BindDrag(tile, item, _overflowRunning, Open);
        else BindPress(tile, Open);
        tile.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            var menu = new ContextMenu();
            Option(menu, L("固定到 Dock", "Pin to Dock"), () => Import(new[] {item.Path}, _items, _items.Count, null));
            AddCloseWindowOption(menu, item, tile);
            ShowMenu(menu, tile);
        };
        return tile;
    }

    private static void Mark(Border tile)
    {
        UIElement art = tile.Child;
        tile.Child = null;
        tile.Child = new Grid { Name = "RunningIcon", Children = { art, new Ellipse { Width = 5, Height = 5, Fill = Brushes.White,
            Stroke = Brushes.SlateGray, StrokeThickness = .6, VerticalAlignment = VerticalAlignment.Bottom } } };
    }

    private readonly LaunchCoordinator _launch = new();
    private readonly System.Diagnostics.Stopwatch _launchTime = System.Diagnostics.Stopwatch.StartNew();
    private ToolTip? _feedback;

    private void OpenApp(DockItem item, Border tile, bool force = false)
    {
        if (!item.IsGroup) TouchAppUsage(AppPath(item));
        OpenAppCore(item, tile, force);
    }

    private void OpenAppCore(DockItem item, Border tile, bool force = false)
    {
        string path = AppPath(item);
        bool app = ShortcutExport.IsAppKey(path);
        var mode = Settings.ModeFor(path);
        // 点击时重新查询。运行图标的两秒刷新周期和显示开关不影响窗口激活。
        bool check = app && !force && mode != LaunchMode.Always;
        var windows = check ? WindowsFor(path) : new List<AppWindow>();
        if (windows.Count > 1)
        {
            if (_feedback != null) _feedback.IsOpen = false;
            var fg = AppWindow.Foreground;
            // 只有存在属于本应用且未最小化的前台窗口时才一键收起；
            // 若窗口都已最小化（即使系统仍把最小化窗留在 Foreground），再次点击应恢复最近使用的窗口。
            bool fgActive = windows.Any(w => w.Handle == fg && !w.IsMinimized);
            var history = _foreground?.History ?? new WindowHistory();
            var next = history.Choose(windows.Select(w => w.Handle).ToArray(), fgActive ? fg : IntPtr.Zero);
            if (next == IntPtr.Zero) MinimizeWindows(windows, item.Name, tile, fg);
            else ActivateWindow(windows.First(w => w.Handle == next), item.Name, tile, toggle: false);
            return;
        }
        bool background = check && windows.Count == 0 && AppWindow.IsRunning(path);
        long now = _launchTime.ElapsedMilliseconds;
        var action = _launch.Decide(path, now, windows.Count != 0, background, mode, force);
        if (action == LaunchAction.Wait) return;
        if (_feedback != null) _feedback.IsOpen = false;
        var menu = new ContextMenu();
        if (action == LaunchAction.Activate)
        {
            ActivateWindow(windows[0], item.Name, tile, toggle: true);
            return;
        }
        else if (action == LaunchAction.Tray)
        {
            menu.Items.Add(new MenuItem { IsEnabled = false, Header = L(
                $"{item.Name} 正在后台运行，可从托盘打开", $"{item.Name} is running in the system tray") });
            Option(menu, L("仍然启动", "Launch anyway"), () => OpenApp(item, _frame, true));
        }
        else
        {
            if (ItemLauncher.TryOpen(item, () => Dispatcher.InvokeAsync(() => _launch.Failed(path, now))) && app && IsVisible)
                ShowFeedback(L($"正在打开 {item.Name}…", $"Opening {item.Name}…"), tile, 1200);
            return;
        }
        ShowMenu(menu, tile.IsVisible && Window.GetWindow(tile) == this ? tile : _frame);
    }

    internal void AddCloseWindowOption(ContextMenu menu, DockItem item, Border tile)
    {
        if (item.IsGroup) return;
        string key = AppPath(item);
        if (!ShortcutExport.IsAppKey(key)) return;
        var windows = WindowsFor(key);
        if (windows.Count == 0) return;
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        string label = windows.Count == 1
            ? L("关闭窗口", "Close window")
            : L($"关闭全部窗口（{windows.Count}）", $"Close all windows ({windows.Count})");
        Option(menu, label, () => CloseWindows(windows, item.Name, tile));
    }

    private void CloseWindows(List<AppWindow> windows, string name, Border tile)
    {
        int sent = 0, blocked = 0;
        foreach (var win in windows)
        {
            var r = win.RequestClose();
            if (r == CloseResult.Sent) sent++;
            else if (r == CloseResult.ElevatedBlocked) blocked++;
        }
        if (blocked > 0 && sent == 0 && IsVisible)
        {
            string label = string.IsNullOrWhiteSpace(name) ? windows[0].Title : name;
            ShowFeedback(L(
                $"{label} 以管理员身份运行，受系统安全限制无法从 Dock 直接关闭，请切入窗口关闭",
                $"{label} is running as administrator; switch to the window to close it."), tile, 2800);
        }
        if (sent > 0)
        {
            // 策略 1：主动从 Dock 右键关闭窗口时放行悬停期刷新，确保图标立即消失；
            // 事件钩子负责 ~90ms 秒响应，250ms 定时器兜底极少数不触发标准销毁事件的窗口。
            _allowHoverRefreshUntil = _launchTime.ElapsedMilliseconds + 2500;
            var refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            refresh.Tick += (_, _) => {
                refresh.Stop();
                if (IsLoaded) Tick();
            };
            refresh.Start();
        }
    }

    private void MinimizeWindows(List<AppWindow> windows, string name, Border tile, IntPtr foreground)
    {
        ClosePreview();
        int minimized = 0, blocked = 0;
        // 先最小化后台窗口、最后最小化当前前台窗口，避免前台窗收起瞬间把焦点让给同应用后台窗而污染最近使用历史。
        foreach (var win in windows.OrderBy(w => w.Handle == foreground ? 1 : 0))
        {
            if (win.IsMinimized) continue;
            var r = win.Minimize();
            if (r == ActivateResult.Minimized) minimized++;
            else if (r == ActivateResult.ElevatedBlocked) blocked++;
        }
        if (foreground != IntPtr.Zero) _foreground?.History.Visit(foreground);
        if (blocked > 0 && minimized == 0 && IsVisible)
        {
            string label = string.IsNullOrWhiteSpace(name) ? windows[0].Title : name;
            ShowFeedback(L(
                $"{label} 以管理员身份运行，受系统安全限制无法从 Dock 直接最小化",
                $"{label} is running as administrator and cannot be minimized from the Dock."), tile, 2800);
        }
    }

    internal void ActivateWindow(AppWindow win, string name, Border tile, bool toggle)
    {
        var outcome = win.Activate(toggle);
        if (outcome == ActivateResult.ElevatedBlocked && IsVisible)
        {
            string label = string.IsNullOrWhiteSpace(name) ? win.Title : name;
            ShowFeedback(L(
                $"{label} 以管理员身份运行，受系统安全限制无法直接切入，请使用 Alt+Tab 切换",
                $"{label} is running as administrator; use Alt+Tab to switch to it."), tile, 2800);
        }
    }

    internal void ShowFeedback(string text, Border tile, int durationMs)
    {
        if (_preview || !IsVisible) return;
        if (_feedback != null) _feedback.IsOpen = false;
        var tip = _feedback = new ToolTip { Content = text,
            PlacementTarget = Window.GetWindow(tile) == this ? tile : _frame,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top, IsHitTestVisible = false };
        tip.IsOpen = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(durationMs) };
        timer.Tick += (_, _) => {
            timer.Stop();
            tip.IsOpen = false;
            if (_feedback == tip) _feedback = null;
        };
        timer.Start();
    }

    private void StopExtras() { _status?.Close(); _status = null; }
}
