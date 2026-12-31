using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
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

using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using System.Runtime.InteropServices;

public partial class DockWindow : Window
{
    private readonly DockPanel _panel = new() { Background = Brushes.Transparent, Margin = new Thickness(13, 8, 13, 8) };
    private readonly Border _frame = new();
    private readonly DockMotion _motion;
    private readonly DockTileTransition _transitions;
    private readonly DockConfigService _config;
    private readonly List<DockItem> _items;
    private readonly ShortcutStore _store;
    private FolderWindow? _folder;
    private readonly bool _preview;
    internal bool IsPreview => _preview;
    private bool _menu;
    internal bool IsMenuOpen => _menu;
    private uint _shellHookMsg;
    private bool _shellHookRegistered;
    private HwndSource? _hwndSource;
    private readonly DispatcherTimer _sync = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _windowDebounce = new() { Interval = TimeSpan.FromMilliseconds(90) };
    public IconVisibilityController Icons { get; }
    public TaskbarVisibilityController Taskbar { get; }
    public AutoHideController AutoHide { get; }
    public AppSettings Settings { get; set; } = null!;
    public Action? SettingsChanged { get; set; }
    /// <summary>设置保存失败且设置窗口不可见时的通知入口，由 AppHost 注入托盘气泡；为空时回退弹窗。</summary>
    internal Action<string>? NotifySaveFailure { get; set; }

    public DockWindow(string? previewDirectory = null)
    {
        _preview = previewDirectory != null;
        IsHitTestVisible = !_preview;
        _config = new DockConfigService(previewDirectory);
        _store = new ShortcutStore(_config.DataDirectory, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        _collectedShortcuts = new CollectedShortcutMap(_config.DataDirectory);
        _collectedShortcuts.Load();
        _items = _config.Load();
        Icons = new IconVisibilityController(_config.DataDirectory);
        Taskbar = new TaskbarVisibilityController(_config.DataDirectory, _nativeTray.Prepare);
        // 启动即后台预查找原生托盘箭头（不阻塞 UI），隐藏任务栏前可直接复用缓存。
        _nativeTray.Prewarm();
        WindowStyle = WindowStyle.None;
        AllowDrop = true;
        AllowsTransparency = Topmost = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        UseLayoutRounding = true;
        _motion = new DockMotion(_frame, _panel);
        _transitions = new DockTileTransition(_panel, OnTransitionsSettled);
        _motion.BeforePlay = () => _transitions.FinishImmediately();
        AutoHide = new AutoHideController(this) { Motion = _motion };
        AutoHide.OnPointerOutside = () => {
            if (_panel.HasPointer && !_panel.IsMouseCaptureWithin) _panel.LeavePointer();
            else if (!_panel.HasPointer && !_panel.IsMouseOver) FlushPendingWindowSync();
        };
        AutoHide.OnWindowOverlapChanged = _ => RefreshSurface();
        AutoHide.HasFlashAlert = () => Settings?.MessageAlert == true && _flash.Count > 0;
        AutoHide.OnAlertStateChanged = SyncEdgeAlert;
        // 非模态设置/搜索窗仅在当前前台激活时才保持 Dock；被全屏或最大化应用盖住后立刻放行下沉。
        AutoHide.ContactOverride = () => _panel.IsMouseCaptureWithin || _appCenter != null || _previewPanel != null ||
            (_panel.HasPointer && Settings.KeepHover) || ((_dragged != null || _liveDrag != null) && Settings.KeepDrag) || _menu ||
            Application.Current.Windows.Cast<Window>().Any(w => w.IsVisible && w.WindowState != WindowState.Minimized &&
                ((w is SettingsWindow or SearchWindow && w.IsActive) || (w is FolderWindow && Settings.KeepFolder)));
        if (!_preview) Microsoft.Win32.SystemEvents.UserPreferenceChanged += ThemeChanged;
        _frame.Child = new ScrollViewer { Content = _panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly };
        var scroll = (ScrollViewer)_frame.Child;
        scroll.PreviewMouseWheel += (_, e) => {
            if (Settings.AutoOverflow && scroll.ScrollableWidth < 1) return;
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - Math.Sign(e.Delta) * Settings.Size);
            e.Handled = true;
        };
        _dwell.Tick += (_, _) => HoverWindows();
        PreviewMouseDown += (_, _) => ClosePreview();
        Content = _frame;
        AcceptDrops(_frame, _items);
        PreviewMouseUp += (_, e) => {
            var tile = _panel.EntryFor(e.OriginalSource);
            if (_appCenter != null && !Editing && tile?.Name != "AppCenter") _appCenter.Close();
            if (_folder == null || Editing) return;
            // 原文件夹图标单独处理开关和右键改名。
            if (tile?.Tag == _folder.Group) return;
            _folder.Dismiss();
        };
        PreviewMouseMove += (_, e) => {
            if (_dragged == null && _liveDrag == null && !_menu && e.LeftButton == MouseButtonState.Released)
                _panel.TrackPointer(e.GetPosition(_panel));
        };
        PreviewKeyDown += (_, e) => {
            if (_liveDrag != null && e.Key == Key.Escape) { e.Handled = true; CancelLiveDrag(); }
        };
        MouseLeave += (_, _) => {
            _panel.LeavePointer();
            if (!_panel.HasPointer) FlushPendingWindowSync();
        };
        _panel.PointerLeft += FlushPendingWindowSync;
        scroll.ScrollChanged += (_, e) => {
            if (e.HorizontalChange != 0 && _panel.IsMouseOver && !Editing) _panel.SetPointer(Mouse.GetPosition(_panel).X);
        };
        _frame.MouseRightButtonUp += (_, e) => { e.Handled = true; MainMenu(); };
        SourceInitialized += (_, _) => {
            PreventActivation(this);
            if (!_preview) RegisterFlashHook();
        };
        SizeChanged += (_, _) => { AutoHide.PositionAtBottom(); ApplyGlass(this, AutoHide.IsOverWindow); };
        IsVisibleChanged += (_, _) => {
            if (!IsVisible) { CancelLiveDrag(); _transitions.FinishImmediately(); }
            if (_flash.Count > 0) RefreshFlashVisuals();
            SyncEdgeAlert();
        };
        Loaded += (_, _) => {
            if (!_preview)
            {
                _foreground = new ForegroundTracker();
                _foreground.WindowsChanged += ScheduleWindowSync;
                _foreground.ForegroundChanged += OnForegroundChangedForFlash;
            }
            RenderDock();
            if (!_preview) { Tick(); _motion.Play(Settings, true); _sync.Start(); }
        };
        _windowDebounce.Tick += (_, _) => {
            _windowDebounce.Stop();
            if (IsLoaded) Tick();
        };
        _sync.Tick += (_, _) => {
            if (!Settings.RememberVisibility || !Settings.HideDesktop) Icons.CancelStartupHide();
            if (!Settings.RememberVisibility || !Settings.HideTaskbar) Taskbar.CancelStartupHide();
            bool iconsBefore = Icons.DesiredVisible, taskbarBefore = Taskbar.DesiredVisible;
            Icons.SyncToDesired();
            Taskbar.SyncToDesired();
            if (iconsBefore != Icons.DesiredVisible || taskbarBefore != Taskbar.DesiredVisible) RenderDock();
            Tick();
        };
        Closed += (_, _) => {
            ClosePreview();
            _transitions.FinishImmediately();
            _windowDebounce.Stop();
            if (_foreground != null)
            {
                _foreground.WindowsChanged -= ScheduleWindowSync;
                _foreground.ForegroundChanged -= OnForegroundChangedForFlash;
            }
            _foreground?.Dispose();
            UnregisterFlashHook();
            if (!_preview) Microsoft.Win32.SystemEvents.UserPreferenceChanged -= ThemeChanged;
            StopDesktopWatch();
            _sync.Stop();
            if (_feedback != null) _feedback.IsOpen = false;
            AutoHide.Dispose();
            StopExtras();
            if (!_preview) RestoreForExit();
        };
    }

    internal static void PreventActivation(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        NativeMethods.SetWindowLong(handle, NativeMethods.GWL_EXSTYLE,
            NativeMethods.GetWindowLong(handle, NativeMethods.GWL_EXSTYLE) | 0x08000080);
    }

    internal static Border ButtonTile(UIElement artwork, string tip, Action? click = null)
    {
        var tile = new Border { Child = artwork, ToolTip = tip, Cursor = Cursors.Hand, Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(12), SnapsToDevicePixels = true };
        if (click != null) tile.MouseLeftButtonUp += (_, e) => {
            e.Handled = true;
            // 议题A：先释放鼠标捕获再执行动作；外部系统浮层（开始/搜索/快速面板）由调用方
            // 通过 Dispatcher 延后到本轮鼠标消息路由完全收尾后再唤起，避免刚开即关。
            if (tile.IsMouseCaptureWithin) tile.ReleaseMouseCapture();
            click();
        };
        return tile;
    }

    internal static TextBlock Glyph(string text, double size = 22) => new() {
        Text = text, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = size, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Opacity = .65 }
    };

    internal static UIElement Artwork(DockItem item, bool mini = false)
    {
        if (item.Children != null && !mini)
        {
            var grid = new UniformGrid { Rows = 2, Columns = 2, Margin = new Thickness(4) };
            foreach (var child in item.Children.Take(4)) grid.Children.Add(Artwork(child, true));
            return new Border { Background = new SolidColorBrush(Color.FromArgb(95, 244, 248, 255)),
                CornerRadius = new CornerRadius(12), Child = grid, Margin = new Thickness(2) };
        }
        if (item.Path is "shell:RecycleBinFolder" or "shell:MyComputerFolder" or "shell:Downloads" or "ms-settings:" or "ms-screenclip:")
            return Glyph(item.Path switch { "shell:RecycleBinFolder" => "\uE74D", "shell:MyComputerFolder" => "\uE7F4",
                "shell:Downloads" => "\uE896", "ms-settings:" => "\uE713", _ => "\uE8C6" }, mini ? 13 : 25);
        var icon = item.IsGroup || item.IsMissing ? null : IconService.GetIcon(ShortcutExport.Resolve(item.Path));
        if (icon == null) return Glyph(item.IsGroup ? "\uE8B7" : "\uE8A5", mini ? 13 : 28);
        return new Image { Source = icon, Margin = new Thickness(mini ? 1 : 3), Stretch = Stretch.Uniform };
    }

    private void ThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color
            or Microsoft.Win32.UserPreferenceCategory.VisualStyle)
            Dispatcher.BeginInvoke(new Action(() => { if (IsLoaded && Settings.FollowTheme) RenderDock(); }));
    }

    internal void PreviewMotion()
    {
        _transitions.FinishImmediately();
        AutoHide.Suspended = false;
        AutoHide.Expand(false);
        _motion.Stop();
        _motion.Play(Settings, false, () => _motion.Play(Settings, true));
    }

    internal Brush IconInk { get; private set; } = Brushes.White;

    private Color FrameColor()
    {
        if (!Settings.FollowTheme) return (Color)ColorConverter.ConvertFromString(Settings.Tint);
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is 0) return Color.FromRgb(32, 43, 62);
        }
        catch (Exception ex) { LogService.Warn("无法读取系统颜色：" + ex.Message); }
        return Color.FromRgb(232, 240, 251);
    }

    internal (int Alpha, bool Glass, bool Enhanced) EffectiveBackdrop(bool overWindow) =>
        AppSettings.ResolveBackdrop(Settings.Alpha, Settings.Glass, Settings.WindowBackdrop, overWindow);

    internal void ApplyGlass(Window target, bool overWindow)
    {
        var (alpha, glass, _) = EffectiveBackdrop(overWindow);
        ShellActions.Glass(target, Settings, alpha, glass);
    }

    internal void StyleFrame(Border frame, bool overWindow = false, bool resetMargin = true)
    {
        var (alpha, _, enhanced) = EffectiveBackdrop(overWindow);
        var color = FrameColor();
        color.A = (byte)(alpha * 255 / 100);
        bool light = color.A > 95 && color.R * .299 + color.G * .587 + color.B * .114 > 150;
        IconInk = light ? new SolidColorBrush(Color.FromRgb(29, 44, 65)) : Brushes.White;
        _panel.Divider = new SolidColorBrush(light ? Color.FromArgb(80, 47, 66, 97) : Color.FromArgb(100, 255, 255, 255));
        if (resetMargin) frame.Margin = new Thickness(6);
        frame.Effect = color.A == 0 ? null : new System.Windows.Media.Effects.DropShadowEffect {
            BlurRadius = enhanced ? 12 : 6, ShadowDepth = 1, Opacity = enhanced ? .32 : .22, Color = Color.FromRgb(9, 18, 35) };
        frame.Background = new SolidColorBrush(color);
        frame.CornerRadius = new CornerRadius(Settings.Radius);
        frame.BorderThickness = new Thickness(1);
        byte borderAlpha = alpha == 0 ? (byte)0 : enhanced ? (byte)(light ? 150 : 125) : (byte)95;
        frame.BorderBrush = new SolidColorBrush(Color.FromArgb(borderAlpha, 255, 255, 255));
    }

    private void RefreshSurface()
    {
        if (!IsLoaded) return;
        StyleFrame(_frame, AutoHide.IsOverWindow, resetMargin: false);
        UpdateToolInk();
        _panel.InvalidateVisual();
        ApplyGlass(this, AutoHide.IsOverWindow);
    }

    private void UpdateToolInk()
    {
        int count = Math.Min(_panel.AfterTools, _panel.Children.Count);
        for (int i = 0; i < count; i++)
        {
            if (_panel.Children[i] is not Border tile) continue;
            UIElement? inner = tile.Child;
            while (inner is Decorator d) inner = d.Child;
            if (tile.Name == "AppCenter" && inner is UniformGrid dots)
            {
                foreach (Border dot in dots.Children) dot.Background = IconInk;
            }
            else if (inner is TextBlock glyph)
            {
                glyph.Foreground = IconInk;
                glyph.Effect = IconInk == Brushes.White
                    ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Opacity = .65 }
                    : null;
            }
        }
    }

    private Border VisibilityButton(bool taskbar)
    {
        bool hidden = taskbar ? TaskbarHidden : !Icons.DesiredVisible;
        var ink = hidden ? Brushes.White : new SolidColorBrush(Color.FromRgb(30, 54, 87));
        string title = taskbar ? L("任务栏", "Taskbar") : L("桌面", "Desktop");
        string action = T((taskbar ? "dock.taskbar." : "dock.icons.") + (hidden ? "show" : "hide"));
        var symbol = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(taskbar
                ? "M4,2 H20 Q22,2 22,4 V16 Q22,18 20,18 H4 Q2,18 2,16 V4 Q2,2 4,2 Z M2,12 H22 M6,15 H7 M10,15 H11 M14,15 H15"
                : "M1,10 Q12,-5 23,10 Q12,25 1,10 Z M15.5,10 A3.5,3.5 0 1 1 8.5,10 A3.5,3.5 0 1 1 15.5,10"),
            Stroke = ink, StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = 24, Height = 20, HorizontalAlignment = HorizontalAlignment.Center
        };
        var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(symbol);
        content.Children.Add(new TextBlock { Text = title, Foreground = ink, FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center, FontSize = Strings.Language == "en-US" ? 10 : 11, Margin = new Thickness(0, 2, 0, 0) });
        var tile = ButtonTile(new Viewbox { StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(2), Child = content },
            action, taskbar ? ToggleTaskbar : ToggleIcons);
        tile.Name = taskbar ? "TaskbarToggle" : "DesktopToggle";
        tile.Background = hidden ? new SolidColorBrush(Color.FromRgb(25, 104, 210))
            : new SolidColorBrush(Color.FromArgb(204, 244, 249, 255));
        System.Windows.Automation.AutomationProperties.SetName(tile, action);
        return tile;
    }

    public void RenderDock()
    {
        ClosePreview();
        _transitions.FinishImmediately();
        AutoHide.FinishMotion();
        AutoHide.Preferences = Settings;
        AutoHide.IdleHideMs = Settings.IdleMs;
        AutoHide.Enabled = !_preview && Settings.AutoHide;
        AutoHide.Smart = Settings.SmartHide;
        AutoHide.AboveTaskbar = Taskbar.DesiredVisible;
        _panel.Spacing = Settings.Gap;
        bool hover = Settings.Motion && Settings.Hover && SystemParameters.ClientAreaAnimation;
        _panel.MaxScale = hover ? Settings.Zoom / 100.0 : 1;
        StyleFrame(_frame, AutoHide.IsOverWindow);
        // 在玻璃底板上方预留透明的动画空间，滚动视口不会裁切抬起的图标。
        double headroom = Math.Max(28, Math.Ceiling(Settings.Size * (_panel.MaxScale - 1) / 2 + Settings.Lift + Settings.Bounce - 8));
        _frame.Margin = new Thickness(6, 6 + headroom, 6, 6);
        ((ScrollViewer)_frame.Child).Margin = new Thickness(0, -headroom, 0, 0);
        _panel.Margin = new Thickness(13, 8 + headroom, 13, 8);
        _panel.Children.Clear();
        if (!Settings.Running) { _windows.Clear(); _runningOrder.Clear(); _signature = ""; }
        Extras();
        ArrangeApps();
        foreach (Border tile in _panel.Children) DockPanel.PrepareTile(tile);
        RefreshFlashVisuals();
        SyncEdgeAlert();
        _panel.BindHover(Settings);
        _panel.InvalidateVisual();
        UpdateLayout();
        AutoHide.PositionAtBottom();
    }

    internal static MenuItem Option(ContextMenu menu, string label, Action action)
    {
        var entry = new MenuItem { Header = label };
        entry.Click += (_, _) => action();
        menu.Items.Add(entry);
        return entry;
    }

    internal void ShowMenu(ContextMenu menu, FrameworkElement target)
    {
        _panel.ClearPointer();
        _menu = true;
        menu.Placement = PlacementMode.MousePoint;
        menu.PlacementTarget = target;
        menu.Closed += (_, _) => { _menu = false; EndMenuWatch(); };
        menu.IsOpen = true;
        BeginMenuWatch(menu);
    }

    private void MainMenu()
    {
        var menu = new ContextMenu();
        Option(menu, T("tray.settings"), OpenSettings);
        Option(menu, L("应用中心", "App Center"), ToggleCenter);
        Option(menu, L("新建文件夹", "New folder"), () => {
            var group = new DockItem { Name = T("group.default"), Children = new() };
            Rename(group, true);
        });
        if (_undo != null) Option(menu, L("撤销上次整理", "Undo last edit"), UndoLastEdit);
        Option(menu, T("dock.search"), () => new SearchWindow { OpenResult = item => OpenApp(item, _frame) }.Show());
        menu.Items.Add(new Separator());
        if (TaskbarHidden) Option(menu, L("临时显示系统任务栏（15 秒）", "Show taskbar for 15 seconds"), RevealTaskbar);
        Option(menu, T(TaskbarHidden ? "dock.taskbar.show" : "dock.taskbar.hide"), ToggleTaskbar);
        Option(menu, T(Icons.DesiredVisible ? "dock.icons.hide" : "dock.icons.show"), ToggleIcons);
        Option(menu, L("恢复桌面与任务栏", "Restore desktop and taskbar"), Restore);
        Option(menu, T("tray.exit"), ExitApplication);
        ShowMenu(menu, _frame);
    }

    internal void RenameGroup(DockItem item, string value)
    {
        Edit(() => item.Name = value, refreshFolder: false);
        // 改名时保留当前按钮，避免鼠标松开时点击目标被重建。
        var tile = _panel.Children.OfType<Border>().FirstOrDefault(t => t.Tag == item && !DockPanel.GetIsExiting(t));
        if (tile != null) tile.ToolTip = item.Name;
    }

    internal void Rename(DockItem item, bool create = false, List<DockItem>? destination = null, Window? owner = null)
    {
        var input = new TextBox { Text = item.Name, Margin = new Thickness(14), Padding = new Thickness(6), MaxLength = 48 };
        var ok = new Button { Content = L("确定", "OK"), IsDefault = true, Width = 84, Height = 30 };
        // IsCancel 让 Esc 直接取消；从应用中心调用时归属调用窗口。
        // 从 Dock 调用时不设 Owner：Dock 会自动隐藏，子窗口随父窗口隐藏会造成新的卡死；用 Topmost 保证可见。
        var cancel = new Button { Content = L("取消", "Cancel"), IsCancel = true, Width = 84, Height = 30, Margin = new Thickness(10, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 14), Children = { ok, cancel } };
        var dialog = new Window { Title = L("文件夹名称", "Folder name"), Width = 320, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize, Content = new StackPanel { Children = { input, buttons } } };
        if (owner != null) dialog.Owner = owner;
        ok.Click += (_, _) => { if (input.Text.Trim().Length > 0) dialog.DialogResult = true; };
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        if (dialog.ShowDialog() == true) Edit(() => { item.Name = input.Text.Trim(); if (create) (destination ?? _items).Add(item); });
    }

    internal double FolderCenter(DockItem item)
    {
        var tile = _panel.Children.OfType<Border>().FirstOrDefault(t => t.Tag == item && !DockPanel.GetIsExiting(t));
        return Left + (tile?.TranslatePoint(new Point(tile.ActualWidth / 2, 0), this).X ?? ActualWidth / 2);
    }

    private void ShowFolder(DockItem item)
    {
        ClosePreview();
        if (_folder?.Group == item && !_folder.IsClosing) { _folder.Dismiss(); return; }
        _folder?.Close();
        _folder = new FolderWindow(this, item, item == _more);
        _folder.Closed += (_, _) => _folder = null;
        _folder.Show();
    }

    internal static void Warn(string error)
    {
        LogService.Warn(error);
        MessageBox.Show(error, "TuckDock", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    internal bool TaskbarHidden => _until.HasValue || !Taskbar.DesiredVisible;

    internal void RestoreForExit()
    {
        // 注销可能被其他程序取消。只在 Closed 停止同步，避免取消后失去校正能力。
        _until = null;
        Taskbar.RestoreOnExit();
        Icons.RestoreOnExit();
    }

    internal void ApplyVisibility()
    {
        if (!Settings.RememberVisibility || (!Settings.HideDesktop && !Settings.HideTaskbar)) return;
        bool entering = _motion.Active && AutoHide.IsExpanded;
        if (Settings.HideDesktop) Icons.HideAtStartup();
        if (Settings.HideTaskbar) Taskbar.HideAtStartup();
        // 重建入口会清除旧图层，在新的任务栏位置继续显示启动动效。
        RenderDock();
        if (entering) _motion.Play(Settings, true);
    }

    private readonly HashSet<string> _unsaved = new();
    internal string UnsavedSections => string.Join(" · ", _unsaved);

    private static SettingsWindow? FindEditor() =>
        Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault(w => w.IsVisible);

    internal void SavePreferences(string? section = null, bool retry = false)
    {
        if (section != null) _unsaved.Add(section);
        if (retry) Settings.RetrySave();
        else Settings.Save();
        if (Settings.SaveError == null) _unsaved.Clear();
        var editor = FindEditor();
        editor?.RefreshNotice();
        // 设置窗口最小化或不在时，页内提示看不见：改走托盘气泡（可点击打开设置），无托盘时回退弹窗。
        if (Settings.SaveError != null && (editor == null || editor.WindowState == WindowState.Minimized))
        {
            string message = L($"尚未保存「{UnsavedSections}」。请打开设置重试，否则下次启动仍可能使用旧设置。",
                $"Unsaved changes ({UnsavedSections}). Open Settings to retry before restarting.");
            if (NotifySaveFailure != null) NotifySaveFailure(message);
            else Warn(message + "\n" + Settings.SaveError);
        }
    }

    /// <summary>切换桌面图标。明确要求显示时同时取消下次启动隐藏。</summary>
    public void ToggleIcons()
    {
        bool show = !Icons.DesiredVisible;
        if (!Icons.SetVisible(show, out string error))
        {
            Warn(error);
            if (!show) return;
        }
        Settings.HideDesktop = Settings.RememberVisibility && !show;
        SavePreferences(L("桌面图标", "Desktop icons"));
        RenderDock();
    }

    /// <summary>切换任务栏，结束临时显示并更新启动选择。</summary>
    public void ToggleTaskbar()
    {
        bool show = TaskbarHidden;
        if (!Taskbar.SetVisible(show, out string error))
        {
            Warn(error);
            if (!show) return;
        }
        _until = null;
        Settings.HideTaskbar = Settings.RememberVisibility && !show;
        SavePreferences(L("任务栏", "Taskbar"));
        RenderDock();
    }

    /// <summary>先恢复本程序接管的桌面和任务栏，再持久化取消隐藏的选择。</summary>
    public void Restore()
    {
        _until = null;
        Settings.HideDesktop = Settings.HideTaskbar = false;
        Icons.RestoreOnExit();
        Taskbar.RestoreOnExit();
        AutoHide.Suspended = false;
        AutoHide.Expand(false);
        RenderDock();
        SavePreferences(L("恢复桌面与任务栏", "Restore desktop and taskbar"));
    }

    internal void OpenStorage()
    {
        try
        {
            Directory.CreateDirectory(_store.DirectoryPath);
            ItemLauncher.Open(new DockItem { Name = "Shortcuts", Path = _store.DirectoryPath });
        }
        catch (Exception ex) { Warn(ex.Message); }
    }

    internal UpdateService Updates { get; } = new();

    public void OpenSettings() => OpenSettings(null);

    public void OpenSettings(int? pageIndex)
    {
        if (FindEditor() is { } open)
        {
            // 最小化不等于关闭：先还原再激活，短暂置前保证从托盘/齿轮打开时出现在前台。
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            if (pageIndex.HasValue) open.NavigateTo(pageIndex.Value);
            open.Activate();
            open.Topmost = true;
            open.Topmost = false;
            return;
        }
        AutoHide.Suspended = false;
        AutoHide.Expand(false);
        // 非模态：设置打开期间 Dock 仍可操作；单实例由 FindEditor 保证。
        new SettingsWindow(Settings, this, SettingsChanged ?? RenderDock, pageIndex ?? 0).Show();
    }

    public void ExitApplication()
    {
        Close();
        Application.Current.Shutdown();
    }
}
