using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TuckDock.Models;
using TuckDock.Services;
using static TuckDock.Services.Strings;

namespace TuckDock.Views;

public sealed partial class SettingsWindow : Window
{
    private readonly AppSettings _prefs;
    private readonly DockWindow _dock;
    private readonly Action _changed;
    private readonly StackPanel _page = new();
    private readonly StackPanel _nav = new();
    private readonly ScrollViewer _body;
    private readonly Border _notice = new() { Background = Brushes.OldLace, Padding = new Thickness(14, 10, 14, 10) };
    private string _section = "";
    private string? _diagFeedback;
    private string? _aboutRenderedTag;
    private int _renderedStatusStyle = -1;
    private System.Windows.Shapes.Ellipse? _aboutNavBadge;
    private Action? _refreshAboutControls;
    private readonly Action _onUpdateStateChanged;
    private int _buildGen;
    private bool _building;
    private DispatcherTimer? _renderCoalesce;
    private int _index;
    private bool _showAdvancedTiming;
    private readonly SolidColorBrush _ink = SettingsTheme.Ink;
    private readonly SolidColorBrush _blue = SettingsTheme.Accent;

    public SettingsWindow(AppSettings settings, DockWindow dock, Action onChanged, int initialPage = 0)
    {
        _prefs = settings;
        _dock = dock;
        _changed = onChanged;
        _onUpdateStateChanged = () => Dispatcher.BeginInvoke(new Action(HandleUpdateStateChanged));
        _dock.Updates.StateChanged += _onUpdateStateChanged;
        Width = 740;
        Height = Math.Min(680, SystemParameters.WorkArea.Height - 24);
        MinWidth = 580;
        MinHeight = 420;
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
        FontSize = 14;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = SettingsTheme.PageBg;
        Foreground = _ink;
        var layout = new Grid { Background = SettingsTheme.PageBg };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(178) });
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        var sidebar = new Border
        {
            Background = SettingsTheme.SidebarBg,
            BorderBrush = SettingsTheme.CardBorder,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(12, 22, 12, 14),
            Child = _nav,
        };
        layout.Children.Add(sidebar);
        _body = new ScrollViewer
        {
            Content = _page,
            Padding = new Thickness(24, 18, 22, 16),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FocusVisualStyle = null,
            Focusable = false,
        };
        _body.Resources.Add(typeof(ScrollBar), SettingsTheme.SlimScrollBarStyle);
        Grid.SetColumn(_body, 1);
        layout.Children.Add(_body);
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(sidebar, 1);
        Grid.SetRow(_body, 1);
        Grid.SetColumnSpan(_notice, 2);
        layout.Children.Add(_notice);
        Content = layout;
        Build(Math.Max(0, Math.Min(6, initialPage)));
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) =>
        {
            _dock.Updates.StateChanged -= _onUpdateStateChanged;
            _refreshAboutControls = null;
            _renderCoalesce?.Stop();
            _renderCoalesce = null;
        };
        // 非模态后外部操作（托盘恢复任务栏、取消固定等）可能改变状态：
        // 仅对会受外部影响的页面（通用/应用管理/桌面与任务栏）按需刷新，避免外观/Dock/动画/关于页无谓重绘与状态丢失。
        Activated += (_, _) =>
        {
            if (!IsLoaded || _building) return;
            RefreshNotice();
            if (_index == 1 && _renderedStatusStyle != _prefs.StatusStyle)
            {
                Build(1);
                return;
            }
            if (_index != 0 && _index != 4 && _index != 5) return;
            System.Windows.Input.Keyboard.ClearFocus();
            double position = _body.VerticalOffset;
            Build(_index);
            Dispatcher.BeginInvoke(new Action(() => _body.ScrollToVerticalOffset(position)), DispatcherPriority.Loaded);
        };
    }

    internal void NavigateTo(int index) => Build(Math.Max(0, Math.Min(6, index)));
    internal void ShowAnimationPage() => Build(3);
    internal void ShowAppsPage() => Build(4);
    internal void ShowDesktopPage() => Build(5);
    internal void ShowAboutPage() => Build(6);

    private void HandleUpdateStateChanged()
    {
        if (!IsLoaded) return;
        if (_aboutNavBadge != null)
        {
            _aboutNavBadge.Visibility = _dock.Updates.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_index != 6) return;
        string? currentTag = _dock.Updates.Latest?.Tag;
        if (!string.Equals(_aboutRenderedTag, currentTag, StringComparison.Ordinal))
        {
            Build(6);
        }
        else
        {
            _refreshAboutControls?.Invoke();
        }
    }

    private void Build(int index)
    {
        if (_building) return;
        _building = true;
        try
        {
        _buildGen++;
        _index = index;
        _aboutNavBadge = null;
        _refreshAboutControls = null;
        Title = T("settings.title");
        string[] names = { T("settings.general"), T("settings.appearance"), "Dock", L("动画", "Animation"), L("应用管理", "Apps"), L("桌面与任务栏", "Desktop & tray"), L("关于与诊断", "About") };
        string[] glyphs = { "\uE713", "\uE790", "\uE74C", "\uE945", "\uE71D", "\uE7F4", "\uE946" };
        _nav.Children.Clear();
        _nav.Children.Add(new TextBlock
        {
            Text = "TuckDock",
            Foreground = _blue,
            FontWeight = FontWeights.Bold,
            FontSize = 20,
            Margin = new Thickness(10, 0, 0, 20),
        });
        for (int i = 0; i < names.Length; i++)
        {
            int id = i;
            bool active = i == index;
            var icon = DockWindow.Glyph(glyphs[i], 15);
            icon.Effect = null;
            icon.Foreground = active ? _blue : SettingsTheme.Muted;
            icon.Margin = new Thickness(0, 0, 10, 0);
            var bar = new Border
            {
                Width = 3,
                Height = 16,
                CornerRadius = new CornerRadius(1.5),
                Background = active ? _blue : Brushes.Transparent,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(bar);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock
            {
                Text = names[i],
                FontSize = 13.5,
                Foreground = active ? _blue : _ink,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
            });
            if (i == 6)
            {
                _aboutNavBadge = new System.Windows.Shapes.Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = new SolidColorBrush(Color.FromRgb(239, 68, 68)),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Visibility = _dock.Updates.HasUpdate ? Visibility.Visible : Visibility.Collapsed,
                };
                row.Children.Add(_aboutNavBadge);
            }
            _nav.Children.Add(DockWindow.ButtonTile(new Border
            {
                Background = active ? SettingsTheme.NavActiveBg : Brushes.Transparent,
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(6, 9, 8, 9),
                Margin = new Thickness(0, 1, 0, 1),
                Child = row,
            }, names[i], () => Build(id)));
        }
        _section = names[index];
        RefreshNotice();
        _body.ScrollToTop();
        _page.Children.Clear();
        _page.Children.Add(new TextBlock
        {
            Text = names[index],
            FontWeight = FontWeights.SemiBold,
            FontSize = 21,
            Foreground = _ink,
            Margin = new Thickness(2, 0, 0, 12),
        });

        switch (index)
        {
            case 0: BuildGeneralPage(); break;
            case 1: BuildAppearancePage(); break;
            case 2: BuildDockPage(); break;
            case 3: BuildAnimationPage(); break;
            case 4: ApplicationPage(); break;
            case 5: BuildDesktopPage(); break;
            default: BuildAboutPage(); break;
        }
        }
        finally
        {
            _building = false;
        }
    }

    private void BuildGeneralPage()
    {
        if (_prefs.OfferLayout)
        {
            _page.Children.Add(SettingsTheme.SectionTitle(L("新版推荐布局", "Recommended layout"), first: true));
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            actions.Children.Add(SettingsTheme.StyledButton(L("应用推荐布局", "Use recommended"), () => { _prefs.ChooseLayout(true); Save(); Build(0); }, primary: true));
            var keep = SettingsTheme.StyledButton(L("保留当前布局", "Keep current"), () => { _prefs.ChooseLayout(false); Save(); Build(0); }, subtle: true);
            keep.Margin = new Thickness(8, 0, 0, 0);
            actions.Children.Add(keep);
            _page.Children.Add(SettingsTheme.Card(
                SettingsTheme.CardRow(L("一键切换推荐外观与隐藏规则", "Switch to recommended look & hiding"),
                    L("保留你已固定的应用与文件夹，启用 44 号图标与玻璃外观。", "Keeps all your pinned apps and folders, using 44px icons and glass."),
                    actions)));
        }

        _page.Children.Add(SettingsTheme.SectionTitle(L("启动", "Startup"), first: !_prefs.OfferLayout));
        if (_dock.IsPreview)
            StartupControls(_prefs.AutoStart ? StartupState.Current : StartupState.Off, _ => true);
        else
            StartupControls(AutoStartService.Inspect(), AutoStartService.SetEnabled);

        _page.Children.Add(SettingsTheme.SectionTitle(L("桌面快捷方式", "Desktop shortcuts")));
        _page.Children.Add(SettingsTheme.Card(
            SwitchRow(L("拖入时收纳桌面快捷方式", "Collect desktop shortcuts on drop"),
                L("默认只固定入口；开启后会收进本机收纳目录，取消固定时还原到桌面。", "Off by default. Moves personal desktop .lnk/.url into storage and restores on unpin."),
                _prefs.Collect, v => _prefs.Collect = v, name: "CollectShortcuts"),
            SettingsTheme.CardRow(L("收纳目录", "Shortcut storage"),
                L("查看已收纳的快捷方式，或返回上一级备份完整配置目录。", "Open storage folder, or go up one level to back up your data."),
                SettingsTheme.StyledButton(L("打开目录", "Open folder"), _dock.OpenStorage, subtle: true))));

        _page.Children.Add(SettingsTheme.SectionTitle(L("语言", "Language")));
        _page.Children.Add(SettingsTheme.Card(
            SettingsTheme.CardRow(L("界面语言", "Display language"),
                L("切换简体中文或英文，立即生效。", "Switch between Simplified Chinese and English immediately."),
                SettingsTheme.StyledButton(L("切换到 English", "切换到简体中文"), () => {
                    _prefs.Language = Strings.Language == "en-US" ? "zh-CN" : "en-US";
                    Strings.Language = _prefs.Language;
                    Save();
                    Build(0);
                }, subtle: true))));
    }

    private void BuildAppearancePage()
    {
        _renderedStatusStyle = _prefs.StatusStyle;
        _page.Children.Add(SettingsTheme.SectionTitle(L("状态栏风格", "Status bar style"), first: true));
        _page.Children.Add(SettingsTheme.Card(
            ChoiceRow(L("显示位置与样式", "Position & style"),
                L("右下角悬浮为经典紧凑样式；顶部状态栏为 26px 极细全宽贴顶条，有窗口自动避让、鼠标触顶呼出，底栏可全屏居中。",
                  "Bottom-right floating (classic) or a slim 26px top bar that dodges windows, reveals at the top edge, and centers the Dock."),
                new[] { L("右下角悬浮（默认）", "Bottom-right floating"), L("顶部状态栏", "Top status bar") },
                _prefs.StatusStyle, v => _prefs.StatusStyle = v)));

        _page.Children.Add(SettingsTheme.SectionTitle(L("底板材质", "Surface")));
        _page.Children.Add(SettingsTheme.Card(
            SwitchRow(L("跟随 Windows 明暗主题", "Follow Windows theme"),
                L("随系统浅色 / 深色模式自动调整底板色调。", "Match Windows light or dark mode automatically."),
                _prefs.FollowTheme, v => { _prefs.FollowTheme = v; Save(); Build(1); }, save: false),
            SwitchRow(L("系统玻璃模糊效果", "System glass blur"),
                L("在半透明底板后方叠加 Windows 毛玻璃模糊。", "Apply DWM blur behind the translucent dock frame."),
                _prefs.Glass, v => _prefs.Glass = v),
            SwitchRow(L("覆盖窗口时显示胶囊底板", "Capsule backdrop over windows"),
                L("默认关闭；开启后浮在应用窗口上方时自动叠加磨砂胶囊底板，纯桌面仍保持原透明度。", "Off by default. Adds a frosted capsule backdrop while floating over app windows."),
                _prefs.WindowBackdrop, v => _prefs.WindowBackdrop = v, name: "WindowBackdropToggle"),
            SliderRow(L("底板不透明度", "Opacity"), L("调到 0 可隐藏底板，呈现纯悬浮图标风格。", "Set to 0 for a borderless floating icon bar."),
                0, 100, _prefs.Alpha, v => _prefs.Alpha = v, suffix: "%"),
            SliderRow(L("边角圆度", "Corner radius"), null, 0, 36, _prefs.Radius, v => _prefs.Radius = v)));

        _page.Children.Add(SettingsTheme.SectionTitle(L("底板颜色", "Tint color")));
        var colors = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var hex in new[] { "#E3EFFF", "#213047", "#A5E9DD", "#C4B4FA", "#FFBBAF" })
        {
            var swatch = new Button
            {
                Width = 34,
                Height = 28,
                Background = (Brush)new BrushConverter().ConvertFromString(hex),
                Style = SettingsTheme.PillButtonStyle,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = hex,
                Foreground = hex == "#213047" ? Brushes.White : _ink,
                Content = !_prefs.FollowTheme && hex == _prefs.Tint ? "✓" : "",
            };
            swatch.Click += (_, _) => { _prefs.FollowTheme = false; _prefs.Tint = hex; Save(); Build(1); };
            colors.Children.Add(swatch);
        }
        _page.Children.Add(SettingsTheme.Card(
            SettingsTheme.CardRow(L("预设配色", "Presets"),
                L("选择任意预设将自动关闭“跟随系统主题”。", "Picking a preset disables Follow Windows theme."),
                colors),
            SettingsTheme.CardRow(L("自定义颜色", "Custom color"),
                L("从调色板任选底板颜色。", "Pick any tint color from the palette."),
                SettingsTheme.StyledButton(L("选择颜色…", "Choose…"), () => {
                    using var picker = new System.Windows.Forms.ColorDialog
                    {
                        FullOpen = true,
                        Color = System.Drawing.ColorTranslator.FromHtml(_prefs.Tint),
                    };
                    if (picker.ShowDialog(new PickerOwner(this)) == System.Windows.Forms.DialogResult.OK)
                    {
                        _prefs.FollowTheme = false;
                        _prefs.Tint = $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}";
                        Save();
                        Build(1);
                    }
                }, subtle: true))));

        var reset = SettingsTheme.StyledButton(L("恢复默认外观", "Reset appearance"), () => { _prefs.ResetAppearance(); Save(); Build(1); }, subtle: true);
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, 8, 0, 0);
        _page.Children.Add(reset);
    }

    private void BuildDockPage()
    {
        int modeIndex = !_prefs.AutoHide ? 0 : _prefs.SmartHide ? 2 : 1;
        var modeBox = Combo(new[]
        {
            L("始终显示", "Always show"),
            L("自动隐藏（有窗快收 · 桌面慢收）", "Auto-hide (fast with windows, slow on desktop)"),
            L("智能隐藏（窗口遮挡时让开）", "Smart hide (dodge overlapping windows)"),
        }, modeIndex, idx => {
            _prefs.AutoHide = idx != 0;
            _prefs.SmartHide = idx == 2;
            _dock.AutoHide.Suspended = false;
            Save();
            Build(2);
        }, width: 235);

        _page.Children.Add(SettingsTheme.SectionTitle(L("显示与隐藏", "Visibility & hiding"), first: true));
        var hideRows = new List<UIElement>
        {
            SettingsTheme.CardRow(L("隐藏方式", "Hide mode"),
                L("自动隐藏会在有窗口时快速下沉、纯桌面时慢收；智能隐藏只在窗口挡住时下沉。", "Auto-hide sinks quickly with windows and slowly on empty desktop; Smart hide dodges overlapping windows."),
                modeBox),
        };

        if (modeIndex != 0 || _prefs.StatusMode == 1)
        {
            hideRows.Add(TierRow(L("有窗口时收起速度", "Hide speed (with windows)"),
                L("鼠标离开后，Dock 多快下沉收起。", "How quickly Dock sinks after you move away."),
                new[] { L("快 (0.8秒)", "Fast (0.8s)"), L("适中 (1.5秒)", "Normal (1.5s)"), L("慢 (3秒)", "Slow (3s)"), L("自定义", "Custom") },
                AppSettings.HideSpeedTier(_prefs.IdleMs),
                tier => { _prefs.IdleMs = AppSettings.HideSpeedMs(tier, _prefs.IdleMs); Save(); Build(2); }));

            hideRows.Add(TierRow(L("无窗口桌面慢收", "Desktop idle hide"),
                L("桌面上没有打开任何窗口时，一段时间不用也会轻轻下沉。", "When no windows are open, sink gently after idle time."),
                new[] { L("较快 (3秒)", "Faster (3s)"), L("适中 (6秒)", "Normal (6s)"), L("较慢 (12秒)", "Slower (12s)"), L("自定义", "Custom") },
                AppSettings.DesktopSpeedTier(_prefs.DesktopIdleMs),
                tier => { _prefs.DesktopIdleMs = AppSettings.DesktopSpeedMs(tier, _prefs.DesktopIdleMs); Save(); Build(2); }));

            hideRows.Add(TierRow(L("底部唤出灵敏度", "Reveal sensitivity"),
                L("鼠标移到屏幕最底边时，多快弹出 Dock。", "How quickly Dock pops up when touching the bottom edge."),
                new[] { L("灵敏", "Sensitive"), L("适中", "Normal"), L("不易误触", "Steady"), L("自定义", "Custom") },
                AppSettings.RevealSensitivityTier(_prefs.EdgeMs, _prefs.EdgePixels),
                tier => {
                    var (ms, px) = AppSettings.RevealSensitivityValues(tier, _prefs.EdgeMs, _prefs.EdgePixels);
                    _prefs.EdgeMs = ms;
                    _prefs.EdgePixels = px;
                    Save();
                    Build(2);
                }));

            var advBtn = SettingsTheme.StyledButton(_showAdvancedTiming ? L("收起 ▴", "Hide ▴") : L("展开 ▸", "Expand ▸"),
                () => { _showAdvancedTiming = !_showAdvancedTiming; Build(2); }, subtle: true);
            advBtn.Padding = new Thickness(10, 4, 10, 4);
            hideRows.Add(SettingsTheme.CardRow(L("高级（精确数值）", "Advanced (exact values)"),
                L("手动微调收起秒数、触底延迟与触发边缘宽度。", "Fine-tune exact seconds, dwell delay, and edge thickness."),
                advBtn));

            if (_showAdvancedTiming)
            {
                hideRows.Add(NumberRow(L("有窗口收起延迟（秒）", "Hide delay with windows (s)"), .2, 180, _prefs.IdleMs / 1000.0, v => _prefs.IdleMs = (int)Math.Round(v * 1000)));
                hideRows.Add(NumberRow(L("纯桌面慢收延迟（秒）", "Desktop idle hide (s)"), 1, 180, _prefs.DesktopIdleMs / 1000.0, v => _prefs.DesktopIdleMs = (int)Math.Round(v * 1000)));
                hideRows.Add(NumberRow(L("触底等待时间（毫秒）", "Reveal dwell (ms)"), 0, 1000, _prefs.EdgeMs, v => _prefs.EdgeMs = (int)v));
                hideRows.Add(NumberRow(L("触底触发范围（像素）", "Trigger edge (px)"), 1, 15, _prefs.EdgePixels, v => _prefs.EdgePixels = (int)v));
            }
        }
        _page.Children.Add(SettingsTheme.Card(hideRows.ToArray()));

        if (modeIndex != 0 || _prefs.StatusMode == 1)
        {
            _page.Children.Add(SettingsTheme.SectionTitle(L("这些时候保持显示", "Keep visible when")));
            var keepRows = new List<UIElement>();
            if (modeIndex == 2)
                keepRows.Add(SwitchRow(L("桌面上没有打开任何窗口", "No windows open on desktop"),
                    L("关闭后，纯桌面也会按上方的“桌面慢收”时间自动下沉。", "Turn off to also auto-hide on empty desktop."),
                    _prefs.KeepDesktop, v => _prefs.KeepDesktop = v));
            keepRows.Add(SwitchRow(L("鼠标停留在 Dock 上", "Pointer is over Dock"), null, _prefs.KeepHover, v => _prefs.KeepHover = v));
            keepRows.Add(SwitchRow(L("打开了 Dock 里的文件夹", "A Dock folder is open"), null, _prefs.KeepFolder, v => _prefs.KeepFolder = v));
            keepRows.Add(SwitchRow(L("正在拖动图标整理", "Dragging icons"), null, _prefs.KeepDrag, v => _prefs.KeepDrag = v));
            _page.Children.Add(SettingsTheme.Card(keepRows.ToArray()));

            _page.Children.Add(SettingsTheme.SectionTitle(L("这些时候自动让开", "Dodge automatically")));
            var dodgeRows = new List<UIElement>();
            if (modeIndex == 2)
            {
                dodgeRows.Add(SwitchRow(L("有窗口最大化时", "Maximized windows"), null, _prefs.DodgeMaximized, v => _prefs.DodgeMaximized = v));
                dodgeRows.Add(SwitchRow(L("普通窗口或分屏靠近底部时", "Overlapping or snapped windows"), null, _prefs.DodgeWindows, v => _prefs.DodgeWindows = v));
            }
            dodgeRows.Add(SwitchRow(L("全屏玩游戏或看视频时不弹出", "Suppress reveal in full screen"),
                L("防止全屏操作鼠标碰到底部时误触弹出 Dock。", "Prevents accidental reveal during full-screen games or videos."),
                _prefs.BlockFullScreen, v => _prefs.BlockFullScreen = v));
            _page.Children.Add(SettingsTheme.Card(dodgeRows.ToArray()));
        }

        _page.Children.Add(SettingsTheme.SectionTitle(L("图标尺寸与排列", "Icons & spacing")));
        _page.Children.Add(SettingsTheme.Card(
            SliderRow(L("图标大小", "Icon size"), null, 36, 68, _prefs.Size, v => _prefs.Size = v),
            SliderRow(L("图标间距", "Icon spacing"), null, 2, 18, _prefs.Gap, v => _prefs.Gap = v)));

        _page.Children.Add(SettingsTheme.SectionTitle(L("放不下时", "When icons overflow")));
        _page.Children.Add(SettingsTheme.Card(
            SwitchRow(L("自动收进叠放图标", "Collapse overflow into stack"),
                L("先向左让位再逐级缩小，仍放不下时把最久未用的图标收进叠放图标；关闭后改用滚轮横滑。", "Shifts left, shrinks smoothly, then stacks least-used items. Turn off to scroll horizontally."),
                _prefs.AutoOverflow, v => _prefs.AutoOverflow = v),
            SliderRow(L("最小缩到", "Minimum icon size"), null, 36, 68, _prefs.MinimumSize, v => _prefs.MinimumSize = v),
            SliderRow(L("主栏最宽占屏幕比例", "Max width of screen"), null, 30, 100, _prefs.WidthPercent, v => _prefs.WidthPercent = v, suffix: "%")));

        _page.Children.Add(SettingsTheme.SectionTitle(L("Dock 上显示", "Show on Dock")));
        _page.Children.Add(SettingsTheme.Card(
            SwitchRow(L("开始菜单按钮", "Start button"), null, _prefs.Start, v => _prefs.Start = v),
            SwitchRow(L("Windows 搜索按钮", "Search button"), null, _prefs.Search, v => _prefs.Search = v),
            SwitchRow(L("正在运行的应用", "Running applications"), null, _prefs.Running, v => _prefs.Running = v),
            SettingsTheme.CardRow(L("同一应用多窗口预览", "Multiple windows preview"),
                L("悬停多窗口图标时展示实时缩略图或简洁标题列表。", "Show live thumbnails or a simple title list on hover."),
                Combo(new[] { L("显示实时缩略图", "Live thumbnails"), L("只显示标题列表", "Title list only") },
                    _prefs.ListOnly ? 1 : 0, idx => { _prefs.ListOnly = idx == 1; Save(); }, width: 170))));
    }

    private void BuildAnimationPage()
    {
        var headRow = new System.Windows.Controls.DockPanel { Margin = new Thickness(2, 2, 0, 6) };
        var previewBtn = SettingsTheme.StyledButton(L("预览收起和展开", "Preview motion"), _dock.PreviewMotion);
        previewBtn.Padding = new Thickness(12, 4, 12, 4);
        System.Windows.Controls.DockPanel.SetDock(previewBtn, Dock.Right);
        headRow.Children.Add(previewBtn);
        headRow.Children.Add(new TextBlock { Text = L("展开与收起", "Reveal & hide"), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = _ink, VerticalAlignment = VerticalAlignment.Center });
        _page.Children.Add(headRow);

        _page.Children.Add(SettingsTheme.Card(
            SwitchRow(L("启用动画", "Enable animations"), L("遵循 Windows 系统动画开关。", "Respects Windows animation preferences."), _prefs.Motion, v => _prefs.Motion = v),
            ChoiceRow(L("展开效果", "Reveal effect"), null, new[] { L("鱼跃龙门", "Leap"), L("整体上浮", "Slide up"), L("淡入", "Fade in"), L("无动画", "None") },
                _prefs.RevealEffect, v => _prefs.RevealEffect = v),
            ChoiceRow(L("收起效果", "Hide effect"), null, new[] { L("珠落水面", "Sink"), L("整体下沉", "Slide down"), L("淡出", "Fade out"), L("无动画", "None") },
                _prefs.HideEffect, v => _prefs.HideEffect = v),
            ChoiceRow(L("波浪方向", "Wave direction"), L("跟随鼠标时，从触底位置向两侧展开。", "Pointer mode expands outward from where you touch the bottom."),
                new[] { L("从左到右", "From left"), L("从中心向两侧", "From center"), L("跟随鼠标", "From pointer") },
                _prefs.Direction, v => _prefs.Direction = v),
            SliderRow(L("动画速度", "Speed"), null, 50, 200, _prefs.Speed, v => _prefs.Speed = v, suffix: "%"),
            SliderRow(L("跳跃高度", "Jump height"), null, 0, 16, _prefs.Bounce, v => _prefs.Bounce = v),
            SliderRow(L("图标先后间隔", "Stagger interval"), null, 0, 90, _prefs.Stagger, v => _prefs.Stagger = v, suffix: " ms")));

        _page.Children.Add(SettingsTheme.SectionTitle(L("悬停效果", "Hover magnification")));
        _page.Children.Add(SettingsTheme.Card(
            SwitchRow(L("悬停时放大图标", "Magnify on hover"), null, _prefs.Hover, v => _prefs.Hover = v),
            ChoiceRow(L("悬停风格", "Hover style"), null, new[] { L("单图标放大", "Single"), L("柔和联动", "Gentle"), L("波浪联动", "Wave") },
                _prefs.HoverStyle, v => _prefs.HoverStyle = v),
            SliderRow(L("带动旁边图标的程度", "Neighbor influence"), null, 0, 100, _prefs.Influence, v => _prefs.Influence = v, suffix: "%"),
            SliderRow(L("放大倍数", "Magnification"), null, 100, 150, _prefs.Zoom, v => _prefs.Zoom = v, suffix: "%"),
            SliderRow(L("上浮距离", "Lift height"), null, 0, 16, _prefs.Lift, v => _prefs.Lift = v),
            SliderRow(L("过渡时长", "Transition duration"), null, 60, 400, _prefs.HoverMs, v => _prefs.HoverMs = v, suffix: " ms"),
            SwitchRow(L("文件夹内轻微放大", "Subtle zoom in folders"), null, _prefs.FolderHover, v => _prefs.FolderHover = v)));

        var reset = SettingsTheme.StyledButton(L("恢复默认动画", "Reset animations"), () => { _prefs.ResetMotion(); Save(); Build(3); }, subtle: true);
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, 8, 0, 0);
        _page.Children.Add(reset);
    }

    private void BuildDesktopPage()
    {
        // 保持紧凑行距，确保 630+ 高度工作区下本页一屏完整可见、不出滚动条。
        _page.Children.Add(SettingsTheme.SectionTitle(L("隐藏系统界面", "Hide system UI"), first: true));
        _page.Children.Add(SettingsTheme.Card(
            SwitchRow(L("隐藏 Windows 任务栏", "Hide Windows taskbar"), null, _dock.TaskbarHidden, v => {
                if (v != _dock.TaskbarHidden) _dock.ToggleTaskbar();
                Build(5);
            }, save: false, padY: 7),
            SwitchRow(L("隐藏桌面图标", "Hide desktop icons"), null, !_dock.Icons.DesiredVisible, v => {
                if (v == _dock.Icons.DesiredVisible) _dock.ToggleIcons();
                Build(5);
            }, save: false, padY: 7),
            SwitchRow(L("记住显隐选择（下次启动生效）", "Remember choice on launch"),
                L("退出 TuckDock 时自动恢复本次隐藏的桌面与任务栏。", "Exiting TuckDock restores items hidden during this session."),
                _prefs.RememberVisibility,
                v => _prefs.SetRememberVisibility(v, !_dock.Icons.DesiredVisible, _dock.TaskbarHidden), padY: 7)));

        _page.Children.Add(SettingsTheme.SectionTitle(L("快捷按钮与状态区", "Buttons & status area")));
        _page.Children.Add(SettingsTheme.Card(
            SwitchRow(L("在 Dock 显示「桌面」按钮", "Show desktop toggle on Dock"), null, _prefs.ShowDesktopToggle, v => _prefs.ShowDesktopToggle = v, padY: 7),
            SwitchRow(L("在 Dock 显示「任务栏」按钮", "Show taskbar toggle on Dock"), null, _prefs.ShowTaskbarToggle, v => _prefs.ShowTaskbarToggle = v, padY: 7),
            SwitchRow(L("显示状态区", "Show status area"), null, _prefs.Status, v => _prefs.Status = v, name: "ShowStatusArea", padY: 7),
            ChoiceRow(L("状态区显示方式", "Status area mode"), null,
                new[] { L("跟随主栏规则", "Follow Dock"), L("定时收起", "Auto-hide"), L("始终显示", "Always show") },
                _prefs.StatusMode, v => _prefs.StatusMode = v, padY: 7)));

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(SettingsTheme.StyledButton(L("恢复桌面与任务栏", "Restore desktop & taskbar"), () => { _dock.Restore(); Build(5); }, primary: true));
        var winBtn = SettingsTheme.StyledButton(L("Windows 任务栏设置", "Windows taskbar settings"),
            () => ItemLauncher.Open(new DockItem { Name = "Windows", Path = "ms-settings:taskbar" }), subtle: true);
        winBtn.Margin = new Thickness(10, 0, 0, 0);
        actions.Children.Add(winBtn);
        _page.Children.Add(actions);

        _page.Children.Add(SettingsTheme.SectionTitle(L("桌面新增收录", "Auto-collect desktop items")));
        var folderBox = new TextBox
        {
            Width = 150,
            Style = SettingsTheme.InputStyle,
            MaxLength = 40,
            Text = string.IsNullOrWhiteSpace(_prefs.WatchFolder) ? "桌面新增" : _prefs.WatchFolder,
        };
        System.Windows.Automation.AutomationProperties.SetName(folderBox, L("收录到主栏文件夹", "Dock folder"));
        void CommitFolder()
        {
            string value = string.IsNullOrWhiteSpace(folderBox.Text) ? "桌面新增" : folderBox.Text.Trim();
            folderBox.Text = value;
            if (value == _prefs.WatchFolder) return;
            _dock.ChangeWatchFolder(value);
            _prefs.WatchFolder = value;
            Save();
        }
        folderBox.LostKeyboardFocus += (_, _) => CommitFolder();
        folderBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitFolder(); e.Handled = true; } };
        _page.Children.Add(SettingsTheme.Card(
            SwitchRow(L("自动收录桌面新项目", "Auto-collect new desktop items"),
                L("桌面新增或创建的文件、文件夹、快捷方式自动加入应用中心，并在主栏的这个文件夹里显示；桌面删除后同步移除。",
                  "Files, folders and shortcuts added to the desktop join the App Center and appear in this dock folder; removals sync too."),
                _prefs.WatchDesktop, v => { _prefs.WatchDesktop = v; _dock.ApplyDesktopWatch(); }, padY: 7),
            SettingsTheme.CardRow(L("收录到主栏文件夹", "Dock folder"), null, folderBox, padY: 7)));
    }

    private void BuildAboutPage()
    {
        string ver = typeof(SettingsWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().First().InformationalVersion.Split('+')[0];

        _page.Children.Add(SettingsTheme.SectionTitle(L("版本信息", "Version"), first: true));
        _page.Children.Add(SettingsTheme.Card(
            SettingsTheme.CardRow($"TuckDock  {ver}",
                $"MIT  ·  Windows {Environment.OSVersion.Version}  ·  github.com/theGu218/TuckDock",
                SettingsTheme.StyledButton(L("更新日志", "Changelog"),
                    () => ItemLauncher.Open(new DockItem { Name = "Changelog", Path = "https://github.com/theGu218/TuckDock/blob/main/CHANGELOG.md" }), subtle: true))));

        var updates = _dock.Updates;
        _aboutRenderedTag = updates.Latest?.Tag;

        var updateHeader = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(2, 16, 0, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        updateHeader.Children.Add(new TextBlock
        {
            Text = L("软件更新", "Software updates"),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _ink,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (updates.HasUpdate && updates.Latest != null)
        {
            updateHeader.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(Color.FromRgb(239, 68, 68)),
                Margin = new Thickness(7, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            updateHeader.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(254, 242, 242)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(254, 202, 202)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 1, 8, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = L($"新版本 {updates.Latest.Tag}", $"New {updates.Latest.Tag}"),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(220, 38, 38)),
                },
            });
        }
        _page.Children.Add(updateHeader);

        int gen = _buildGen;
        var statusText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = SettingsTheme.Muted,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Height = 6,
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = _blue,
            Background = new SolidColorBrush(Color.FromRgb(226, 234, 246)),
            BorderThickness = new Thickness(0),
            Visibility = Visibility.Collapsed,
        };
        var fallbackLink = SettingsTheme.StyledButton(L("网络异常？手动前往发布页", "Open release page manually"), () => {
            string tag = updates.Latest?.Tag ?? "";
            string url = tag.Length > 0
                ? "https://github.com/theGu218/TuckDock/releases/tag/" + tag
                : "https://github.com/theGu218/TuckDock/releases";
            ItemLauncher.Open(new DockItem { Name = "Release", Path = url });
        }, subtle: true);
        fallbackLink.FontSize = 12;
        fallbackLink.Padding = new Thickness(10, 3, 10, 3);
        fallbackLink.HorizontalAlignment = HorizontalAlignment.Left;
        fallbackLink.Margin = new Thickness(0, 8, 0, 0);
        fallbackLink.Visibility = Visibility.Collapsed;

        var statusStack = new StackPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        statusStack.Children.Add(statusText);
        statusStack.Children.Add(progressBar);
        statusStack.Children.Add(fallbackLink);

        var checkBtn = SettingsTheme.StyledButton(L("检查更新", "Check now"), async () => {
            _diagFeedback = null;
            await updates.CheckAsync(_prefs, Save, silent: false);
        });

        var updateNowBtn = SettingsTheme.StyledButton(L("更新到最新版", "Update now"), async () => {
            if (updates.IsDownloading)
            {
                updates.CancelDownload();
                return;
            }
            if (!updates.HasUpdate) return;
            await updates.DownloadAndApplyAsync(() => _dock.ExitApplication());
        }, primary: true);
        updateNowBtn.Margin = new Thickness(8, 0, 0, 0);

        void RefreshAboutControls()
        {
            if (_buildGen != gen) return;
            if (!string.IsNullOrEmpty(_diagFeedback))
            {
                statusText.Text = _diagFeedback;
                statusText.Foreground = SettingsTheme.Muted;
            }
            else if (!string.IsNullOrEmpty(updates.ErrorText))
            {
                statusText.Text = updates.ErrorText;
                statusText.Foreground = new SolidColorBrush(Color.FromRgb(200, 40, 40));
            }
            else if (!string.IsNullOrEmpty(updates.StatusText))
            {
                statusText.Text = updates.StatusText;
                statusText.Foreground = updates.HasUpdate ? _ink : SettingsTheme.Muted;
            }
            else
            {
                statusText.Text = _prefs.LastUpdateCheckUtc == 0
                    ? L("启动后会自动检测更新，也可手动点击检查。", "Checks automatically after startup, or click Check now.")
                    : L("上次检查：", "Last check: ") + new DateTime(_prefs.LastUpdateCheckUtc, DateTimeKind.Utc).ToLocalTime().ToString("g");
                statusText.Foreground = SettingsTheme.Muted;
            }

            progressBar.Visibility = (updates.IsDownloading || updates.IsApplying) ? Visibility.Visible : Visibility.Collapsed;
            progressBar.IsIndeterminate = updates.IsApplying || (updates.IsDownloading && updates.TotalBytes <= 0);
            if (!progressBar.IsIndeterminate) progressBar.Value = updates.ProgressPercent;

            fallbackLink.Visibility = !string.IsNullOrEmpty(updates.ErrorText) ? Visibility.Visible : Visibility.Collapsed;

            checkBtn.IsEnabled = !updates.IsChecking && !updates.IsDownloading && !updates.IsApplying;
            if (updates.IsDownloading)
            {
                updateNowBtn.Content = L("取消下载", "Cancel");
                updateNowBtn.IsEnabled = true;
            }
            else if (updates.IsApplying)
            {
                updateNowBtn.Content = L("正在应用…", "Applying…");
                updateNowBtn.IsEnabled = false;
            }
            else
            {
                updateNowBtn.Content = !string.IsNullOrEmpty(updates.ErrorText) && updates.HasUpdate
                    ? L("重试更新", "Retry update")
                    : L("更新到最新版", "Update now");
                updateNowBtn.IsEnabled = updates.HasUpdate && !updates.IsChecking;
            }
        }

        _refreshAboutControls = RefreshAboutControls;
        RefreshAboutControls();

        var updateBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        updateBtns.Children.Add(checkBtn);
        updateBtns.Children.Add(updateNowBtn);

        var statusRow = new Grid { Margin = new Thickness(14, 10, 14, 10) };
        statusRow.ColumnDefinitions.Add(new ColumnDefinition());
        statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        statusRow.Children.Add(statusStack);
        Grid.SetColumn(updateBtns, 1);
        statusRow.Children.Add(updateBtns);

        var updateCardRows = new List<UIElement>
        {
            ChoiceRow(L("更新通道", "Update channel"), null,
                new[] { L("正式版", "Stable"), L("预览版及正式版", "Preview + stable") },
                _prefs.UpdateChannel, v => {
                    _prefs.UpdateChannel = v;
                    _ = updates.CheckAsync(_prefs, Save, silent: false);
                }),
            statusRow,
        };

        if (updates.HasUpdate && updates.Latest != null)
        {
            var notesHeader = new TextBlock
            {
                Text = L($"本次更新内容（{updates.Latest.Tag}）", $"What's new in {updates.Latest.Tag}"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _ink,
                Margin = new Thickness(0, 0, 0, 6),
            };
            var notesScroll = new ScrollViewer
            {
                MaxHeight = 165,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
                Content = new TextBlock
                {
                    Text = UpdateService.FormatReleaseNotes(updates.Latest.Notes),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12.5,
                    LineHeight = 20,
                    Foreground = SettingsTheme.Ink,
                },
            };
            notesScroll.Resources.Add(typeof(ScrollBar), SettingsTheme.SlimScrollBarStyle);

            var notesBox = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(248, 250, 253)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(226, 236, 248)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 10, 10),
                Child = notesScroll,
            };
            var notesWrap = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };
            notesWrap.Children.Add(notesHeader);
            notesWrap.Children.Add(notesBox);
            updateCardRows.Add(notesWrap);
        }

        _page.Children.Add(SettingsTheme.Card(updateCardRows.ToArray()));

        _page.Children.Add(SettingsTheme.SectionTitle(L("反馈与诊断", "Feedback & diagnostics")));
        var diagBtns = new StackPanel { Orientation = Orientation.Horizontal };
        diagBtns.Children.Add(SettingsTheme.StyledButton(L("复制诊断信息", "Copy diagnostics"), () => {
            string info = "TuckDock " + UpdateChecker.CurrentVersion + " | Windows " + Environment.OSVersion.Version +
                " | " + DesktopIconService.GetProcessIntegrityLevel() + " | log: " + (LogService.FilePath ?? "n/a");
            try
            {
                System.Windows.Clipboard.SetText(info);
                _diagFeedback = L("诊断信息已复制，粘贴到 issue 即可。", "Diagnostics copied; paste into the issue.");
                RefreshAboutControls();
            }
            catch (Exception ex) { LogService.Warn("复制诊断信息失败：" + ex.Message); }
        }, subtle: true));
        var logBtn = SettingsTheme.StyledButton(T("settings.openlogs"), () => {
            if (LogService.FilePath != null) ItemLauncher.Open(new DockItem { Name = "Logs", Path = Path.GetDirectoryName(LogService.FilePath)! });
        }, subtle: true);
        logBtn.Margin = new Thickness(8, 0, 0, 0);
        diagBtns.Children.Add(logBtn);

        _page.Children.Add(SettingsTheme.Card(
            SettingsTheme.CardRow(L("提交问题或建议", "Report issue or idea"),
                L("打开 GitHub Issues 页面反馈体验问题。", "Open GitHub Issues to report bugs or suggest features."),
                SettingsTheme.StyledButton(L("打开 Issues", "Open Issues"),
                    () => ItemLauncher.Open(new DockItem { Name = "Issues", Path = "https://github.com/theGu218/TuckDock/issues/new/choose" }))),
            SettingsTheme.CardRow(L("诊断信息与日志", "Diagnostics & logs"),
                L("复制版本、系统与运行级别信息，方便排查问题。", "Copy version, OS and integrity info for troubleshooting."),
                diagBtns)));
    }

    private void StartupControls(StartupState state, Func<bool, bool> apply)
    {
        if (state == StartupState.Unavailable)
        {
            _page.Children.Add(SettingsTheme.Card(
                SettingsTheme.CardRow(T("settings.autostart"),
                    L("无法读取开机自启项。请检查权限后重新打开设置。", "Cannot read the startup entry. Check permissions and reopen Settings."),
                    new TextBlock { Text = L("不可用", "Unavailable"), Foreground = SettingsTheme.Muted, FontSize = 12.5 })));
            return;
        }
        void Change(bool enabled)
        {
            if (apply(enabled))
            {
                _prefs.AutoStart = enabled;
                _dock.SavePreferences(L("自启动偏好副本（系统启动项已更新）", "Startup preference copy (Windows entry updated)"));
            }
            else DockWindow.Warn(L("未能确认自启动更改，请检查权限和启动项。", "Could not verify startup changes. Check permissions and the startup entry."));
            Build(0);
        }

        var rows = new List<UIElement>
        {
            SwitchRow(T("settings.autostart"), T("settings.autostart.hint"), state != StartupState.Off, Change, save: false, name: "AutoStartToggle"),
        };
        if (state == StartupState.Different)
        {
            var repair = SettingsTheme.StyledButton(L("改用当前程序自启动", "Use this copy at startup"), () => Change(true), primary: true);
            repair.Name = "RepairStartup";
            rows.Add(SettingsTheme.CardRow(L("检测到自启动指向旧路径", "Startup points to another copy"),
                L("更新后将替换为当前程序路径。", "Replaces the previous startup command with this copy."),
                repair));
        }
        _page.Children.Add(SettingsTheme.Card(rows.ToArray()));
    }

    internal static string RecoveryNotice(AppSettings prefs)
    {
        string reason = prefs.Recovery switch
        {
            AppSettings.RecoveryKind.Backup => L("已从 settings.txt.bak 载入备份。", "Loaded settings from settings.txt.bak. "),
            AppSettings.RecoveryKind.Defaults => L("设置和备份均不可用，已使用默认值。", "No usable settings or backup. Using defaults. "),
            AppSettings.RecoveryKind.Partial => L("已保留可读取的设置，跳过无效字段。", "Kept valid settings and skipped invalid entries. "),
            _ => "",
        };
        if (reason.Length == 0) return "";
        return reason + L("已取消自动隐藏桌面和任务栏。", "Automatic desktop and taskbar hiding is off. ") +
            (prefs.ReadBlocked ? L("请检查文件权限或占用。", "Check file access.") : "");
    }

    internal void RefreshNotice()
    {
        _notice.Visibility = Visibility.Collapsed;
        string message = RecoveryNotice(_prefs);
        if (_prefs.SaveError == null && message.Length == 0) return;
        var row = new System.Windows.Controls.DockPanel();
        var retry = SettingsTheme.StyledButton(_prefs.SaveError == null ? L("保存当前设置", "Save settings") : L("重试保存", "Retry save"),
            () => _dock.SavePreferences(retry: true));
        retry.Padding = new Thickness(12, 5, 12, 5);
        retry.VerticalAlignment = VerticalAlignment.Center;
        retry.Margin = new Thickness(12, 0, 0, 0);
        System.Windows.Controls.DockPanel.SetDock(retry, Dock.Right);
        row.Children.Add(retry);
        if (_prefs.SaveError != null)
        {
            string sections = _dock.UnsavedSections.Length > 0 ? _dock.UnsavedSections : L("恢复的设置", "Recovered settings");
            message = L($"尚未保存「{sections}」。", $"Unsaved changes ({sections}). ") +
                L("请检查文件占用和写入权限后重试。", "Check file access and retry.");
        }
        if (_prefs.ReadBlocked) message += L("保存会使用当前设置，原文件另存为 .original。",
            " Saving uses the current settings and preserves the original as .original.");
        row.Children.Add(new TextBlock
        {
            Foreground = Brushes.SaddleBrown,
            TextWrapping = TextWrapping.Wrap,
            Text = message,
            ToolTip = _prefs.SaveError,
            VerticalAlignment = VerticalAlignment.Center,
        });
        _notice.Child = row;
        _notice.Visibility = Visibility.Visible;
    }

    private void Save() { _dock.SavePreferences(_section); _changed(); }

    // 滑块拖动每 tick 全量重建会卡界面：合帧到 60ms 一次。
    private void QueueRender()
    {
        if (_renderCoalesce == null)
        {
            _renderCoalesce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            _renderCoalesce.Tick += (_, _) => { _renderCoalesce.Stop(); _dock.RenderDock(); };
        }
        _renderCoalesce.Stop();
        _renderCoalesce.Start();
    }

    private UIElement SwitchRow(string title, string? subtitle, bool value, Action<bool> change, bool save = true, string? name = null, double padY = 10)
    {
        var toggle = SettingsTheme.ToggleSwitch(value, v => { change(v); if (save) Save(); }, name: name, accessibleName: title);
        return SettingsTheme.CardRow(title, subtitle, toggle, padY);
    }

    private static ComboBox Combo(string[] options, int selected, Action<int> change, double width = 175)
    {
        var box = new ComboBox { ItemsSource = options, SelectedIndex = selected, Width = width, Padding = new Thickness(8, 5, 8, 5) };
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) change(box.SelectedIndex); };
        return box;
    }

    private UIElement ChoiceRow(string title, string? subtitle, string[] options, int selected, Action<int> change, double padY = 10)
    {
        var box = Combo(options, selected, idx => { change(idx); Save(); });
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        return SettingsTheme.CardRow(title, subtitle, box, padY);
    }

    private UIElement TierRow(string title, string? subtitle, string[] options, int selected, Action<int> onPick)
    {
        var box = Combo(options, selected, idx => { if (idx < 3) onPick(idx); }, width: 165);
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        return SettingsTheme.CardRow(title, subtitle, box);
    }

    private UIElement NumberRow(string title, double min, double max, double value, Action<double> change)
    {
        var box = new TextBox { Width = 96, Style = SettingsTheme.InputStyle, Text = value.ToString("0.###"), ToolTip = $"{min} – {max}" };
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        void Commit()
        {
            if (double.TryParse(box.Text, out var n) && !double.IsNaN(n))
            {
                n = Math.Min(max, Math.Max(min, n));
                n = min < 1 ? Math.Round(n, 3) : Math.Round(n);
                if (n != value) { value = n; change(n); Save(); }
            }
            box.Text = value.ToString("0.###");
        }
        box.LostKeyboardFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
        return SettingsTheme.CardRow(title, null, box, padY: 8);
    }

    private UIElement SliderRow(string title, string? subtitle, int min, int max, int current, Action<int> change, string suffix = "")
    {
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var value = new TextBlock
        {
            Text = current + suffix,
            Foreground = _blue,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Width = 52,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = current,
            Width = 170,
            Style = SettingsTheme.SliderStyle,
            IsSnapToTickEnabled = true,
        };
        System.Windows.Automation.AutomationProperties.SetName(slider, title);
        slider.ValueChanged += (_, _) => { value.Text = slider.Value.ToString("0") + suffix; change((int)slider.Value); QueueRender(); };
        slider.PreviewMouseLeftButtonUp += (_, _) => Save();
        slider.KeyUp += (_, _) => Save();
        right.Children.Add(slider);
        right.Children.Add(value);
        return SettingsTheme.CardRow(title, subtitle, right);
    }

    private void Field(string label, Control control)
    {
        System.Windows.Automation.AutomationProperties.SetName(control, label);
        _page.Children.Add(SettingsTheme.Card(SettingsTheme.CardRow(label, null, control)));
    }

    private void Hint(string text) => _page.Children.Add(new TextBlock
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontSize = 12.5,
        LineHeight = 20,
        Foreground = SettingsTheme.Muted,
        Margin = new Thickness(2, 4, 2, 10),
    });
}
