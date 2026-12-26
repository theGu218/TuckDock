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

internal sealed class StatusWindow : Window
{
    private readonly Border _frame = new();
    private readonly DockWindow _dock;
    private readonly AutoHideController _hide;
    private readonly TextBlock _network = DockWindow.Glyph("\uE701", 17);
    private readonly TextBlock _sound = DockWindow.Glyph("\uE767", 19);
    private readonly TextBlock _clock = Label();
    private readonly TextBlock _battery = Label();
    private readonly TextBlock _settingsGlyph = DockWindow.Glyph("\uE713", 17);
    private readonly Border _settingsButton;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch _statusWatch = Stopwatch.StartNew();
    private long _lastDevicePollMs = -10_000;
    private int _deviceTick;
    private string _lastClock = "";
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
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 3, 6, 3), Height = 44 };
        Border Add(TextBlock icon, string tip, Action action)
        {
            Border button = DockWindow.ButtonTile(icon, tip, action);
            button.Padding = new Thickness(7, 0, 7, 0);
            row.Children.Add(button);
            return button;
        }
        void AfterMouseUp(Action action) => Dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        var tray = Add(DockWindow.Glyph("\uE70E", 14), L("显示隐藏的图标", "Show hidden icons"), () => AfterMouseUp(dock.RevealTray));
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

        _frame.Child = row;
        _frame.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            ShowContextMenu(_frame, menu => {
                DockWindow.Option(menu, L("Windows 设置", "Windows Settings"), () => OpenSystemTarget("ms-settings:"));
            });
        };
        Content = _frame;
        SizeChanged += (_, _) => { _hide.PositionAtBottom(); _dock.ApplyGlass(this, _hide.IsOverWindow); };
        IsVisibleChanged += (_, _) => { if (IsVisible) UpdateClock(); };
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

    private void ShowContextMenu(FrameworkElement target, Action<ContextMenu> populate)
    {
        var menu = new ContextMenu();
        populate(menu);
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        DockWindow.Option(menu, L("任务管理器", "Task Manager"), () => OpenSystemTarget("taskmgr.exe"));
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

    internal void Apply(bool preview)
    {
        IsHitTestVisible = !preview;
        RefreshSurface();
        var settings = _dock.Settings;
        _hide.Preferences = settings;
        _hide.Smart = settings.StatusMode == 0 && settings.SmartHide;
        _hide.Enabled = !preview && (settings.StatusMode == 1 || settings.StatusMode == 0 && settings.AutoHide);
        _hide.IdleHideMs = settings.IdleMs;
        _hide.AboveTaskbar = _dock.Taskbar.DesiredVisible;
        if (!IsLoaded || !_hide.Enabled) _hide.Expand(false);
        UpdateStatus();
        _hide.PositionAtBottom();
        _dock.ApplyGlass(this, _hide.IsOverWindow);
        if (!preview) _timer.Start();
    }

    private void RefreshSurface()
    {
        _dock.StyleFrame(_frame, _hide.IsOverWindow);
        _settingsButton.ToolTip = L("Windows 设置", "Windows Settings");
        foreach (Border button in ((StackPanel)_frame.Child).Children)
        {
            if (button.Child is not TextBlock text) continue;
            text.Foreground = _dock.IconInk;
            text.Effect = _dock.IconInk == Brushes.White ? new System.Windows.Media.Effects.DropShadowEffect
                { BlurRadius = 4, ShadowDepth = 1, Opacity = .65 } : null;
        }
        if (IsLoaded) _dock.ApplyGlass(this, _hide.IsOverWindow);
    }

    private void RefreshBeforeReveal()
    {
        UpdateClock();
        if (_statusWatch.ElapsedMilliseconds - _lastDevicePollMs >= 250)
        {
            _deviceTick = 0;
            UpdateDevices();
        }
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        string text = now.ToString("HH:mm") + "\n" + now.ToString("MM/dd");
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
