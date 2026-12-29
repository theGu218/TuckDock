using System;
using System.Collections.Generic;
using System.Diagnostics;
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

using System.Net.NetworkInformation;
using Forms = System.Windows.Forms;
using WpfDockPanel = System.Windows.Controls.DockPanel;

internal sealed class StatusWindow : Window
{
    internal const double TopBarHeight = 26;

    private readonly Border _frame = new();
    private readonly DockWindow _dock;
    private readonly AutoHideController _hide;
    private readonly StackPanel _leftRow = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _rightRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 3, 6, 3), Height = 44 };
    private readonly TextBlock _trayGlyph = DockWindow.Glyph("\uE70E", 14);
    private readonly TextBlock _network = DockWindow.Glyph("\uE701", 17);
    private readonly TextBlock _sound = DockWindow.Glyph("\uE767", 19);
    private readonly TextBlock _clock = Label();
    private readonly TextBlock _battery = Label();
    private readonly TextBlock _settingsGlyph = DockWindow.Glyph("\uE713", 17);
    private readonly TextBlock _appLabel = new()
    {
        Foreground = Brushes.White,
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
        MaxWidth = 220,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Text = L("桌面", "Desktop"),
    };
    private readonly Border _settingsButton;
    private readonly List<Border> _rightButtons = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch _statusWatch = Stopwatch.StartNew();
    private long _lastDevicePollMs = -10_000;
    private int _deviceTick;
    private string _lastClock = "";
    private bool _isTopBar;
    private string? _updateTag;

    private static TextBlock Label() => new() { Foreground = Brushes.White, FontSize = 12,
        FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = .75 } };

    internal StatusWindow(DockWindow dock)
    {
        _dock = dock;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = ShowInTaskbar = false;
        Topmost = AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        SourceInitialized += (_, _) => DockWindow.PreventActivation(this);
        _hide = new AutoHideController(this)
        {
            RightAligned = true,
            ContactOverride = () => _dock.Editing || _dock.IsMenuOpen || NativeTray.IsOpen,
            OnBeforeShow = RefreshBeforeReveal,
            OnWindowOverlapChanged = _ => RefreshSurface(),
        };

        Border Add(TextBlock icon, string tip, Action action)
        {
            Border button = DockWindow.ButtonTile(icon, tip, action);
            button.Padding = new Thickness(7, 0, 7, 0);
            _rightRow.Children.Add(button);
            _rightButtons.Add(button);
            return button;
        }
        void AfterMouseUp(Action action) => Dispatcher.BeginInvoke(DispatcherPriority.Normal, action);

        // 顶部状态栏左侧：蓝色四格系统快捷菜单 + 当前前台应用名（右下角模式下整体折叠隐藏）。
        var logo = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2, Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < 4; i++)
            logo.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0, 126, 229)), Margin = new Thickness(.55), CornerRadius = new CornerRadius(.6) });
        Border logoBtn = null!;
        logoBtn = DockWindow.ButtonTile(logo, L("系统菜单（右键打开开始菜单）", "System menu (right-click for Start)"),
            () => ShowSystemMenu(logoBtn));
        logoBtn.Padding = new Thickness(7, 0, 7, 0);
        logoBtn.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            AfterMouseUp(() => ShellActions.OpenStartMenu());
        };
        _leftRow.Children.Add(logoBtn);

        Border appBtn = null!;
        appBtn = DockWindow.ButtonTile(_appLabel, L("当前窗口与桌面快捷操作", "Active window & desktop shortcuts"),
            () => ShowActiveAppMenu(appBtn));
        appBtn.Padding = new Thickness(7, 0, 8, 0);
        _leftRow.Children.Add(appBtn);
        _leftRow.Visibility = Visibility.Collapsed;

        var tray = Add(_trayGlyph, L("显示隐藏的图标", "Show hidden icons"), () => AfterMouseUp(dock.RevealTray));
        tray.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            ShowContextMenu(tray, menu => {
                DockWindow.Option(menu, L("显示隐藏的图标", "Show hidden icons"), dock.RevealTray);
            });
        };

        var net = Add(_network, L("网络与快速设置", "Network and quick settings"), () => AfterMouseUp(() => ShellActions.Keys(0x5b, 0x41)));
        net.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            ShowContextMenu(net, menu => {
                DockWindow.Option(menu, L("网络和 Internet 设置", "Network and Internet settings"), () => OpenSystemTarget("ms-settings:network"));
                DockWindow.Option(menu, L("代理设置", "Proxy settings"), () => OpenSystemTarget("ms-settings:network-proxy"));
            });
        };

        var audio = Add(_sound, L("音量 · 滚轮调节 · 右键菜单", "Volume · scroll to adjust · right-click for menu"), () => AfterMouseUp(() => ShellActions.Keys(0x5b, 0x41)));
        audio.MouseWheel += (_, e) => { ShellActions.Keys((ushort)(e.Delta > 0 ? 0xaf : 0xae)); UpdateStatus(); };
        audio.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            bool muted = AudioLevel.Read() == -1;
            ShowContextMenu(audio, menu => {
                DockWindow.Option(menu, muted ? L("取消静音", "Unmute") : L("静音", "Mute"), () => { ShellActions.Keys(0xad); UpdateStatus(); });
                DockWindow.Option(menu, L("打开音量合成器", "Open volume mixer"), () => OpenSystemTarget("ms-settings:apps-volume"));
                DockWindow.Option(menu, L("声音设置", "Sound settings"), () => OpenSystemTarget("ms-settings:sound"));
            });
        };

        var power = Add(_battery, L("电池", "Battery"), () => AfterMouseUp(() => ShellActions.Keys(0x5b, 0x41)));
        power.Visibility = (Forms.SystemInformation.PowerStatus.BatteryChargeStatus & Forms.BatteryChargeStatus.NoSystemBattery) != 0 ?
            Visibility.Collapsed : Visibility.Visible;
        power.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            ShowContextMenu(power, menu => {
                DockWindow.Option(menu, L("电源和电池设置", "Power and battery settings"), () => OpenSystemTarget("ms-settings:powersleep"));
                DockWindow.Option(menu, L("节能模式设置", "Battery saver settings"), () => OpenSystemTarget("ms-settings:batterysaver"));
            });
        };

        var clock = Add(_clock, L("日历与通知", "Calendar and notifications"), () => AfterMouseUp(() => ShellActions.Keys(0x5b, 0x4e)));
        clock.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            ShowContextMenu(clock, menu => {
                DockWindow.Option(menu, L("调整日期和时间", "Adjust date and time"), () => OpenSystemTarget("ms-settings:dateandtime"));
                DockWindow.Option(menu, L("通知设置", "Notification settings"), () => OpenSystemTarget("ms-settings:notifications"));
            });
        };

        _settingsButton = Add(_settingsGlyph, L("Windows 设置", "Windows Settings"), () => OpenSystemTarget("ms-settings:"));
        _settingsButton.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            ShowContextMenu(_settingsButton, menu => {
                DockWindow.Option(menu, L("Windows 设置", "Windows Settings"), () => OpenSystemTarget("ms-settings:"));
            });
        };

        var layout = new WpfDockPanel { LastChildFill = true };
        WpfDockPanel.SetDock(_leftRow, Dock.Left);
        WpfDockPanel.SetDock(_rightRow, Dock.Right);
        layout.Children.Add(_leftRow);
        layout.Children.Add(_rightRow);
        layout.Children.Add(new Border { Background = DockPanel.HitSurface });
        _frame.Child = layout;
        _frame.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            ShowContextMenu(_frame, menu => {
                DockWindow.Option(menu, L("Windows 设置", "Windows Settings"), () => OpenSystemTarget("ms-settings:"));
            });
        };
        Content = _frame;
        SizeChanged += (_, _) => { _hide.PositionAtBottom(); ApplyBarGlass(); };
        IsVisibleChanged += (_, _) => {
            if (!IsVisible) return;
            UpdateClock();
            if (_isTopBar && !_dock.IsPreview) UpdateActiveApp(AppWindow.Foreground);
        };
        _timer.Tick += (_, _) => {
            if (!IsVisible) return;
            UpdateClock();
            if (++_deviceTick >= 2)
            {
                _deviceTick = 0;
                UpdateDevices();
            }
        };
        Closed += (_, _) => { _timer.Stop(); _hide.Dispose(); };
    }

    private void ShowSystemMenu(FrameworkElement target)
    {
        var menu = new ContextMenu();
        DockWindow.Option(menu, L("关于本机", "About this PC"), () => OpenSystemTarget("ms-settings:about"));
        DockWindow.Option(menu, L("TuckDock 设置", "TuckDock Settings"), () => _dock.OpenSettings());
        DockWindow.Option(menu, L("任务管理器", "Task Manager"), () => OpenSystemTarget("taskmgr.exe"));
        menu.Items.Add(new Separator());
        DockWindow.Option(menu, L("锁定屏幕", "Lock screen"), () => ShellActions.LockWorkStation());
        DockWindow.Option(menu, L("重新启动…", "Restart…"), () => ConfirmPower(restart: true));
        DockWindow.Option(menu, L("关机…", "Shut down…"), () => ConfirmPower(restart: false));
        _dock.ShowMenu(menu, target);
    }

    private void ShowActiveAppMenu(FrameworkElement target)
    {
        var menu = new ContextMenu();
        DockWindow.Option(menu, L("显示桌面", "Show desktop"), () => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => ShellActions.Keys(0x5b, 0x44))));
        menu.Items.Add(new Separator());
        DockWindow.Option(menu, T(_dock.TaskbarHidden ? "dock.taskbar.show" : "dock.taskbar.hide"), _dock.ToggleTaskbar);
        DockWindow.Option(menu, T(_dock.Icons.DesiredVisible ? "dock.icons.hide" : "dock.icons.show"), _dock.ToggleIcons);
        menu.Items.Add(new Separator());
        DockWindow.Option(menu, L("切换为右下角状态区", "Switch to bottom-right status"), () => SwitchStatusStyle(0));
        _dock.ShowMenu(menu, target);
    }

    private static void ConfirmPower(bool restart)
    {
        string prompt = restart
            ? L("确定要立即重新启动电脑吗？请先保存未保存的工作。", "Restart this PC now? Please save any unsaved work first.")
            : L("确定要立即关闭电脑吗？请先保存未保存的工作。", "Shut down this PC now? Please save any unsaved work first.");
        if (MessageBox.Show(prompt, "TuckDock", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            ShellActions.PowerCommand(restart);
    }

    private void SwitchStatusStyle(int style)
    {
        if (_dock.Settings.StatusStyle == style) return;
        _dock.Settings.StatusStyle = style;
        _dock.SavePreferences(L("外观", "Appearance"));
        (_dock.SettingsChanged ?? _dock.RenderDock)();
    }

    private void ShowContextMenu(FrameworkElement target, Action<ContextMenu> populate)
    {
        var menu = new ContextMenu();
        populate(menu);
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        DockWindow.Option(menu, L("任务管理器", "Task Manager"), () => OpenSystemTarget("taskmgr.exe"));
        DockWindow.Option(menu,
            _isTopBar ? L("切换为右下角状态区", "Switch to bottom-right status") : L("切换为顶部状态栏", "Switch to top status bar"),
            () => SwitchStatusStyle(_isTopBar ? 0 : 1));
        if (!string.IsNullOrWhiteSpace(_updateTag))
        {
            var upd = DockWindow.Option(menu,
                L($"● 发现新版本 {_updateTag}（点击更新）", $"● New version {_updateTag} (Update)"),
                () => _dock.OpenSettings(6));
            upd.Foreground = new SolidColorBrush(Color.FromRgb(220, 38, 38));
        }
        DockWindow.Option(menu, L("TuckDock 设置", "TuckDock Settings"), () => _dock.OpenSettings());
        _dock.ShowMenu(menu, target);
    }

    private static void OpenSystemTarget(string target)
    {
        if (ItemLauncher.TryOpenViaExplorer(target, "", "")) return;
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { LogService.Warn($"无法打开 {target}：{ex.Message}"); }
    }

    private void ApplyBarGlass() => _dock.ApplyGlass(this, _hide.IsOverWindow, _isTopBar ? 0 : null);

    internal void Apply(bool preview)
    {
        IsHitTestVisible = !preview;
        var settings = _dock.Settings;
        bool topBar = settings.StatusStyle == 1;
        bool styleChanged = topBar != _isTopBar;
        _isTopBar = topBar;

        _hide.TopAnchored = topBar;
        _hide.RightAligned = !topBar;
        _leftRow.Visibility = topBar ? Visibility.Visible : Visibility.Collapsed;
        _leftRow.Height = TopBarHeight;
        _leftRow.Margin = new Thickness(8, 0, 0, 0);

        if (topBar)
        {
            SizeToContent = SizeToContent.Manual;
            Height = TopBarHeight;
            _rightRow.Height = TopBarHeight;
            _rightRow.Margin = new Thickness(0, 0, 10, 0);
            _trayGlyph.Text = "\uE70D";
            _trayGlyph.FontSize = 11;
            _network.FontSize = 13.5;
            _sound.FontSize = 14.5;
            _settingsGlyph.FontSize = 13.5;
            foreach (var btn in _rightButtons) btn.Padding = new Thickness(6, 0, 6, 0);
        }
        else
        {
            ClearValue(WidthProperty);
            ClearValue(HeightProperty);
            SizeToContent = SizeToContent.WidthAndHeight;
            _rightRow.Height = 44;
            _rightRow.Margin = new Thickness(6, 3, 6, 3);
            _trayGlyph.Text = "\uE70E";
            _trayGlyph.FontSize = 14;
            _network.FontSize = 17;
            _sound.FontSize = 19;
            _settingsGlyph.FontSize = 17;
            foreach (var btn in _rightButtons) btn.Padding = new Thickness(7, 0, 7, 0);
        }
        if (styleChanged) _lastClock = "";

        RefreshSurface();
        _hide.Preferences = settings;
        _hide.Smart = settings.StatusMode == 0 && settings.SmartHide;
        _hide.Enabled = !preview && (settings.StatusMode == 1 || settings.StatusMode == 0 && settings.AutoHide);
        _hide.IdleHideMs = settings.IdleMs;
        _hide.AboveTaskbar = _dock.Taskbar.DesiredVisible;
        if (!IsLoaded || !_hide.Enabled) _hide.Expand(false);
        UpdateStatus();
        if (topBar)
            UpdateActiveApp(preview ? IntPtr.Zero : AppWindow.Foreground);
        _hide.PositionAtBottom();
        ApplyBarGlass();
        if (!preview) _timer.Start();
    }

    internal void UpdateActiveApp(IntPtr hwnd)
    {
        if (!_isTopBar) return;
        string name = _dock.IsPreview
            ? L("桌面", "Desktop")
            : AppWindow.DescribeForegroundApp(hwnd, Strings.Language);
        if (_appLabel.Text != name) _appLabel.Text = name;
    }

    private void RefreshSurface()
    {
        _dock.StyleFrame(_frame, _hide.IsOverWindow);
        if (_isTopBar)
        {
            _frame.Margin = new Thickness(0);
            _frame.CornerRadius = new CornerRadius(0);
            _frame.BorderThickness = new Thickness(0, 0, 0, 1);
            _frame.Effect = null;
        }
        _settingsButton.ToolTip = L("Windows 设置", "Windows Settings");
        var ink = _dock.IconInk;
        System.Windows.Media.Effects.Effect? shadow = ink == Brushes.White
            ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = .65 }
            : null;
        _appLabel.Foreground = ink;
        _appLabel.Effect = shadow;
        foreach (Border button in _rightButtons)
        {
            if (button.Child is not TextBlock text) continue;
            text.Foreground = ink;
            text.Effect = shadow;
        }
        if (IsLoaded) ApplyBarGlass();
    }

    private void RefreshBeforeReveal()
    {
        UpdateClock();
        if (_isTopBar && !_dock.IsPreview) UpdateActiveApp(AppWindow.Foreground);
        if (_statusWatch.ElapsedMilliseconds - _lastDevicePollMs >= 250)
        {
            _deviceTick = 0;
            UpdateDevices();
        }
    }

    private void UpdateClock()
    {
        string text = WindowSyncPolicy.FormatStatusClock(DateTime.Now, _isTopBar, Strings.Language);
        if (text != _lastClock)
        {
            _lastClock = text;
            _clock.Text = text;
        }
    }

    private void UpdateStatus()
    {
        _deviceTick = 0;
        UpdateClock();
        UpdateDevices();
    }

    private void UpdateDevices()
    {
        _lastDevicePollMs = _statusWatch.ElapsedMilliseconds;
        var p = Forms.SystemInformation.PowerStatus;
        _battery.Text = (p.PowerLineStatus == Forms.PowerLineStatus.Online ? "⚡" : "") + p.BatteryLifePercent.ToString("P0");
        try
        {
            var links = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel).ToList();
            bool wifi = links.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
            _network.Text = wifi ? "\uE701" : links.Count > 0 ? "\uE839" : "\uE774";
            _network.ToolTip = wifi ? "Wi-Fi" : links.Count > 0 ? L("网络已连接", "Connected") : L("未连接", "Offline");
        }
        catch (NetworkInformationException) { _network.Text = "\uE774"; }
        int? level = AudioLevel.Read();
        _sound.Text = level switch { -1 => "\uE74F", <= 30 => "\uE993", <= 65 => "\uE994", _ => "\uE995" };
        _sound.ToolTip = level == -1 ? L("已静音", "Muted") : level.HasValue ? level + "%" : L("音量不可用", "Volume unavailable");
    }

    /// <summary>同步状态区右键菜单中的新版本提示（右下角齿轮已改为 Windows 设置，不再叠加红点）。</summary>
    internal void SetUpdateBadge(string? versionTag)
    {
        _updateTag = string.IsNullOrWhiteSpace(versionTag) ? null : versionTag!.Trim();
    }
}
