using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using TuckDock.Models;
using TuckDock.Services;
using static TuckDock.Services.Strings;

namespace TuckDock.Views;

internal sealed class AppCenterWindow : Window
{
    private readonly DockWindow _dock;
    private readonly List<DockItem> _trail = new();
    private List<DockItem> CurrentMine => _trail.LastOrDefault()?.Children ?? _dock.Catalog;

    private readonly ScrollViewer _scroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        CanContentScroll = false,
        PanningMode = PanningMode.VerticalOnly,
        Margin = new Thickness(0, 2, 0, 0),
    };
    private readonly UniformGrid _grid = new() { Columns = 5, VerticalAlignment = VerticalAlignment.Top };
    private readonly UniformGrid _cards = new() { Columns = 3, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBox _query = new()
    {
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        VerticalContentAlignment = VerticalAlignment.Center,
        FontSize = 14,
        MaxLength = 120,
    };
    private readonly TextBlock _empty = Text("", 14, fg: Muted);
    private readonly TextBlock _section = Text("", 14, bold: true);
    private readonly TextBlock _help = Text("", 12, fg: Muted);
    private readonly Button _back, _tabMine, _tabAll, _addBtn, _viewCardsBtn, _viewListBtn, _auxToggle;
    private readonly Border _viewSwitch;

    private bool _showingAll, _allListView, _showAux, _sourceLoaded, _sourceLoading, _menu, _dialog;
    private string? _activeCategoryKey;
    private List<ScanEntry> _sourceEntries = new();
    /// <summary>可选全局默认扫描注入，供测试探针构造无隐私的确定性示例源；正式运行为 null。</summary>
    internal static Func<List<ScanEntry>>? DefaultSourceLoader { get; set; }
    /// <summary>可选单实例扫描注入。</summary>
    internal Func<List<ScanEntry>>? SourceLoader { get; set; }

    private DockItem? _drag;
    private OutsideClickMonitor? _monitor;
    private static readonly SemaphoreSlim IconSlots = new(4);
    private int _generation;

    private static readonly Brush Ink = SettingsTheme.Ink;
    private static readonly Brush Muted = SettingsTheme.Muted;
    private static readonly Brush Blue = SettingsTheme.Accent;
    private static readonly Brush Pale = SettingsTheme.AccentPale;
    private static readonly Brush PaleHover = SettingsTheme.AccentHover;
    private static readonly Brush CardBg = SettingsTheme.CardBg;
    private static readonly Brush TrackBg = SettingsTheme.Brush(229, 238, 249);
    private static readonly Brush CardHover = SettingsTheme.Brush(237, 244, 255);
    private static readonly Brush CardLine = SettingsTheme.Brush(216, 228, 245);
    private static readonly Brush CardLineHover = SettingsTheme.Brush(158, 192, 242);
    private static readonly Brush FolderBoxBg = SettingsTheme.Brush(234, 242, 253);
    private static readonly Brush FolderBoxLine = SettingsTheme.Brush(206, 223, 247);

    internal AppCenterWindow(DockWindow dock, Func<List<ScanEntry>>? sourceLoader = null)
    {
        _dock = dock;
        SourceLoader = sourceLoader;
        Owner = dock;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = AllowsTransparency = true;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
        Width = Math.Min(640, SystemParameters.PrimaryScreenWidth - 16);
        double bottom = dock.Top + ((Border)dock.Content).Margin.Top - 10;
        Height = Math.Min(bottom, 540);
        Top = Math.Max(0, bottom - Height);
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;

        var layout = new System.Windows.Controls.DockPanel();
        Content = new Border
        {
            CornerRadius = new CornerRadius(24),
            Background = SettingsTheme.Brush(245, 248, 253),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(20, 16, 20, 12),
            Child = layout,
        };
        void Row(UIElement child, Dock side = Dock.Top) { System.Windows.Controls.DockPanel.SetDock(child, side); layout.Children.Add(child); }

        // 顶部栏：左侧「我的应用 / 全部应用」分段切换，右侧精简动作与关闭。
        var head = new System.Windows.Controls.DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        _addBtn = PillButton(L("＋ 添加", "+ Add"), Pale, PaleHover, Blue, OpenAddMenu);
        _viewCardsBtn = SegmentButton(L("分类", "Categories"), () => SetAllView(false));
        _viewListBtn = SegmentButton(L("列表", "List"), () => SetAllView(true));
        _viewSwitch = SegmentGroup(10, new Thickness(0, 0, 6, 0), _viewCardsBtn, _viewListBtn);
        _viewSwitch.Visibility = Visibility.Collapsed;

        var close = PillButton("×", Pale, PaleHover, Blue, Close, width: 32);
        close.FontSize = 17;
        close.Padding = new Thickness(0, 0, 0, 2);
        close.Margin = new Thickness(6, 0, 0, 0);
        close.ToolTip = L("关闭", "Close");

        var rightActions = SettingsTheme.HStack(_addBtn, _viewSwitch, close);
        System.Windows.Controls.DockPanel.SetDock(rightActions, Dock.Right);
        head.Children.Add(rightActions);

        _tabMine = SegmentButton(L("我的应用", "My Apps"), () => SwitchTab(false), padX: 14, fontSize: 13.5);
        _tabAll = SegmentButton(L("全部应用", "All Apps"), () => SwitchTab(true), padX: 14, fontSize: 13.5);
        var tabBar = SegmentGroup(12, default, _tabMine, _tabAll);
        tabBar.HorizontalAlignment = HorizontalAlignment.Left;
        head.Children.Add(tabBar);
        Row(head);

        // 全局统一搜索栏
        var hint = Text(L("搜索我的应用与全部应用", "Search my apps & all apps"), 13.5, fg: Muted);
        hint.Margin = new Thickness(36, 0, 0, 0);
        hint.IsHitTestVisible = false;
        var lens = SettingsTheme.IconGlyph("\uE721", 15, Blue, new Thickness(12, 0, 0, 0));
        lens.HorizontalAlignment = HorizontalAlignment.Left;
        _query.Margin = new Thickness(34, 0, 36, 0);
        _query.Foreground = Ink;
        var clear = PillButton("×", Brushes.Transparent, Pale, Muted, () => { _query.Clear(); _query.Focus(); }, width: 28, height: 28);
        clear.FontSize = 15;
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.Margin = new Thickness(0, 0, 6, 0);
        clear.Visibility = Visibility.Collapsed;
        Row(new Border
        {
            Child = new Grid { Children = { lens, _query, hint, clear } },
            Height = 40,
            Background = Brushes.White,
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            BorderBrush = SettingsTheme.Brush(206, 219, 239),
        });

        // 子导航行：返回键 + 区域标题与计数
        _back = PillButton("‹", Pale, PaleHover, Blue, Back, width: 28, height: 26);
        _back.FontSize = 16;
        _back.Padding = new Thickness(0, 0, 0, 2);
        _back.Margin = new Thickness(0, 0, 8, 0);
        _back.ToolTip = L("返回上一级", "Back");
        _section.MaxWidth = Width - 90;
        var pathRow = SettingsTheme.HStack(_back, _section);
        pathRow.Margin = new Thickness(2, 10, 0, 6);
        Row(pathRow);

        // 底部轻提示栏 + 低调辅助项开关
        var footer = new System.Windows.Controls.DockPanel { Margin = new Thickness(2, 8, 2, 0) };
        _auxToggle = PillButton("", Brushes.Transparent, Pale, Muted, ToggleAux, height: 24);
        _auxToggle.FontSize = 11.5;
        _auxToggle.Padding = new Thickness(8, 0, 8, 0);
        _auxToggle.Visibility = Visibility.Collapsed;
        System.Windows.Controls.DockPanel.SetDock(_auxToggle, Dock.Right);
        footer.Children.Add(_auxToggle);
        footer.Children.Add(_help);
        Row(footer, Dock.Bottom);

        // 中间滚轮滚动内容区（复用设置主题纤细圆角滚动条）
        _scroll.Resources.Add(typeof(ScrollBar), SettingsTheme.SlimScrollBarStyle);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        layout.Children.Add(new Grid { Children = { _scroll, _empty } });

        _query.TextChanged += (_, _) =>
        {
            hint.Visibility = _query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = _query.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (_query.Text.Trim().Length > 0 && !_sourceLoaded && !_sourceLoading)
                _ = EnsureSourceLoadedAsync();
            _scroll.ScrollToTop();
            Refresh();
        };

        PreviewMouseWheel += (_, e) =>
        {
            if (_scroll.ScrollableHeight <= 0) return;
            _scroll.ScrollToVerticalOffset(Math.Max(0, Math.Min(_scroll.ScrollableHeight, _scroll.VerticalOffset - e.Delta * 0.65)));
            e.Handled = true;
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Back();
            else if (e.Key == Key.PageDown) _scroll.PageDown();
            else if (e.Key == Key.PageUp) _scroll.PageUp();
            else if (e.Key == Key.Enter && _query.IsKeyboardFocused && _grid.Children.Count > 0 &&
                     _grid.Children[0] is Border first && first.Tag is DockItem firstItem)
                Open(firstItem, fromSource: !AppCatalog.ContainsPath(_dock.Catalog, firstItem.Path) && !firstItem.IsGroup);
            else return;
            e.Handled = true;
        };

        SourceInitialized += (_, _) => _monitor = new OutsideClickMonitor(
            new WindowInteropHelper(this).Handle,
            new WindowInteropHelper(dock).Handle,
            Dismiss);
        Closed += (_, _) => { _generation++; _monitor?.Dispose(); };
        Deactivated += (_, _) => { if (_monitor?.Registered != true) Dismiss(); };
        Loaded += (_, _) => { _query.Focus(); _ = EnsureSourceLoadedAsync(); };

        UpdateHeaderStyle();
        Refresh();
    }

    private static TextBlock Text(string text, double size, bool bold = false, Brush? fg = null) =>
        SettingsTheme.Label(text, size, fg ?? Ink, bold: bold, ellipsis: true);

    private static Border SegmentGroup(double radius, Thickness margin, params Button[] buttons) => new()
    {
        Background = TrackBg,
        CornerRadius = new CornerRadius(radius),
        Padding = new Thickness(3),
        Margin = margin,
        Child = SettingsTheme.HStack(buttons),
    };

    private static bool IsSystemPath(string path) =>
        path is "shell:RecycleBinFolder" or "shell:MyComputerFolder" or "shell:Downloads" or "ms-settings:" or "ms-screenclip:";

    private static ControlTemplate RoundButtonTemplate(double radius, Brush hoverBg)
    {
        var bd = new FrameworkElementFactory(typeof(Border)) { Name = "bd" };
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = bd };
        var over = new Trigger { Property = IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
        template.Triggers.Add(over);
        return template;
    }

    private static Button PillButton(string text, Brush bg, Brush hoverBg, Brush fg, Action click, double width = double.NaN, double height = 30)
    {
        var btn = new Button
        {
            Content = text,
            Foreground = fg,
            Background = bg,
            BorderThickness = new Thickness(0),
            Height = height,
            Cursor = Cursors.Hand,
            Padding = new Thickness(12, 0, 12, 0),
            FontSize = 12.5,
            Template = RoundButtonTemplate(10, hoverBg),
        };
        if (!double.IsNaN(width)) btn.Width = width;
        btn.Click += (_, _) => click();
        return btn;
    }

    private static Button SegmentButton(string text, Action click, double padX = 11, double fontSize = 12)
    {
        var btn = PillButton(text, Brushes.Transparent, PaleHover, Muted, click, height: 28);
        btn.Padding = new Thickness(padX, 0, padX, 0);
        btn.FontSize = fontSize;
        btn.Template = RoundButtonTemplate(9, PaleHover);
        return btn;
    }

    private static void StyleSegment(Button btn, bool active)
    {
        btn.Background = active ? Brushes.White : Brushes.Transparent;
        btn.Foreground = active ? Blue : Muted;
        btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        btn.Template = RoundButtonTemplate(9, active ? Brushes.White : PaleHover);
    }

    private void UpdateHeaderStyle()
    {
        StyleSegment(_tabMine, !_showingAll);
        StyleSegment(_tabAll, _showingAll);
        StyleSegment(_viewCardsBtn, !_allListView);
        StyleSegment(_viewListBtn, _allListView);
        bool searching = !string.IsNullOrWhiteSpace(_query.Text);
        _addBtn.Visibility = !_showingAll && !searching ? Visibility.Visible : Visibility.Collapsed;
        _viewSwitch.Visibility = _showingAll && !searching && _activeCategoryKey == null ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void SwitchTab(bool all)
    {
        if (_showingAll == all) return;
        _showingAll = all;
        _activeCategoryKey = null;
        _scroll.ScrollToTop();
        UpdateHeaderStyle();
        if (_showingAll && !_sourceLoaded && !_sourceLoading) _ = EnsureSourceLoadedAsync();
        Refresh();
    }

    internal void SetAllView(bool listView)
    {
        _allListView = listView;
        _activeCategoryKey = null;
        _scroll.ScrollToTop();
        UpdateHeaderStyle();
        Refresh();
    }

    private void ToggleAux() { _showAux = !_showAux; _scroll.ScrollToTop(); Refresh(); }

    private void ShowContextMenu(ContextMenu menu, UIElement target, PlacementMode placement)
    {
        _menu = true;
        menu.PlacementTarget = target;
        menu.Placement = placement;
        menu.Closed += (_, _) => _menu = false;
        menu.IsOpen = true;
    }

    private void OpenAddMenu()
    {
        var menu = new ContextMenu();
        DockWindow.Option(menu, L("添加应用或快捷方式…", "Add apps or shortcuts…"),
            () => Dialog(() => _dock.PickCatalogApps(this, CurrentMine)));
        DockWindow.Option(menu, L("新建文件夹", "New folder"), () =>
        {
            _query.Clear();
            Dialog(() => _dock.Rename(new DockItem { Name = T("group.default"), Children = new() }, true, CurrentMine, owner: this));
            Refresh();
        });
        int missingCount = DockTree.Leaves(_dock.Catalog).Count(i => i.IsMissing);
        if (missingCount > 0)
        {
            menu.Items.Add(new Separator());
            DockWindow.Option(menu,
                L($"清理失效项（{missingCount}）", $"Clean up missing items ({missingCount})"),
                () => _dock.ChangeCatalog(() => AppCatalog.RemoveMissing(_dock.Catalog)));
        }
        ShowContextMenu(menu, _addBtn, PlacementMode.Bottom);
    }

    internal async Task EnsureSourceLoadedAsync(bool force = false)
    {
        if (_sourceLoading || (_sourceLoaded && !force)) return;
        _sourceLoading = true;
        try
        {
            var loader = SourceLoader ?? DefaultSourceLoader;
            var known = DockTree.Leaves(_dock.Catalog).Select(i => i.Path).ToList();
            var scanned = await Task.Run(() =>
            {
                if (loader != null) return loader();
                var list = ProgramShortcuts.Scan(new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                });
                ProgramShortcuts.ClassifyAll(list, known);
                return list;
            });
            if (Dispatcher.HasShutdownStarted) return;
            await Dispatcher.InvokeAsync(() =>
            {
                _sourceEntries = scanned;
                _sourceLoaded = true;
                _sourceLoading = false;
                if (IsVisible && (_showingAll || !string.IsNullOrWhiteSpace(_query.Text))) Refresh();
            });
        }
        catch (Exception ex)
        {
            _sourceLoading = false;
            LogService.Warn("读取开始菜单应用源失败：" + ex.Message);
        }
    }

    private void Dismiss() { if (!_menu && !_dialog && !_dock.Editing && IsVisible) Close(); }

    private void Dialog(Action action) { _dialog = true; try { action(); } finally { _dialog = false; } }

    private void Back()
    {
        if (_query.Text.Length > 0) { _query.Clear(); return; }
        if (_showingAll)
        {
            if (_activeCategoryKey != null) { _activeCategoryKey = null; _scroll.ScrollToTop(); UpdateHeaderStyle(); Refresh(); return; }
            Close();
            return;
        }
        if (_trail.Count == 0) { Close(); return; }
        _trail.RemoveAt(_trail.Count - 1);
        _scroll.ScrollToTop();
        Refresh();
    }

    private void Open(DockItem item, bool fromSource)
    {
        if (!fromSource && item.IsGroup) { _trail.Add(item); _scroll.ScrollToTop(); Refresh(); return; }
        _dock.LaunchFromCatalog(item);
    }

    internal void Refresh()
    {
        int generation = ++_generation;
        if (_trail.Count > 0 && !_dock.Catalog.Contains(_trail[0])) _trail.Clear();
        UpdateHeaderStyle();
        if (!string.IsNullOrWhiteSpace(_query.Text)) RenderSearch(generation);
        else if (_showingAll) RenderAllApps(generation);
        else RenderMyApps(generation);
    }

    private void ShowGrid(bool showBack, string sectionTitle, string helpText, bool showAux,
        IReadOnlyList<DockItem> items, bool allowReorder, Func<DockItem, bool> fromSource, string emptyText, int generation)
    {
        _back.Visibility = showBack ? Visibility.Visible : Visibility.Collapsed;
        _section.Text = sectionTitle;
        _help.Text = helpText;
        UpdateAuxToggle(showAux);
        _scroll.Content = _grid;
        _grid.Children.Clear();
        foreach (var item in items)
            _grid.Children.Add(AppTile(item, allowReorder, fromSource(item), generation));
        _empty.Text = emptyText;
        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderSearch(int generation)
    {
        foreach (var leaf in DockTree.Leaves(_dock.Catalog)) leaf.RefreshAvailability();
        var results = AppCatalog.SearchCombined(_dock.Catalog, _sourceEntries, _query.Text, _showAux);
        ShowGrid(
            showBack: true,
            sectionTitle: L($"搜索结果   {results.Count}", $"Results   {results.Count}"),
            helpText: L("按 Enter 打开第一项  ·  拖动固定到主栏", "Press Enter to open first  ·  Drag to pin to Dock"),
            showAux: true,
            items: results,
            allowReorder: false,
            fromSource: item => !AppCatalog.ContainsPath(_dock.Catalog, item.Path),
            emptyText: _sourceLoading && results.Count == 0
                ? L("正在搜索本机应用…", "Searching installed apps…")
                : L("未找到匹配的应用", "No matching apps"),
            generation: generation);
    }

    private void RenderMyApps(int generation)
    {
        var list = CurrentMine;
        string title = _trail.LastOrDefault()?.Name ?? L("我的应用", "My Apps");
        ShowGrid(
            showBack: _trail.Count > 0,
            sectionTitle: $"{title}   {list.Count}",
            helpText: L("拖动排序、分组或固定到主栏  ·  右键管理", "Drag to sort, group or pin  ·  Right-click to manage"),
            showAux: false,
            items: list,
            allowReorder: true,
            fromSource: _ => false,
            emptyText: _trail.Count > 0
                ? L("此文件夹暂无应用", "This folder is empty")
                : L("这里放你固定或收藏的应用，也可去「全部应用」浏览", "Pinned and saved apps appear here, or browse All Apps"),
            generation: generation);
    }

    private void RenderAllApps(int generation)
    {
        string allHelp = L("点击启动或拖到主栏固定  ·  右键加入我的应用", "Click to open or drag to Dock  ·  Right-click to save");
        if (!_sourceLoaded)
        {
            _back.Visibility = Visibility.Collapsed;
            _section.Text = L("全部应用", "All Apps");
            _help.Text = allHelp;
            UpdateAuxToggle(false);
            _scroll.Content = _cards;
            _cards.Children.Clear();
            _empty.Text = L("正在读取本机应用…", "Loading installed apps…");
            _empty.Visibility = Visibility.Visible;
            return;
        }

        var visibleEntries = _sourceEntries.Where(e => _showAux || !e.IsAuxiliary).ToList();
        if (_allListView)
        {
            ShowGrid(false, L($"全部应用   {visibleEntries.Count}", $"All Apps   {visibleEntries.Count}"),
                allHelp, true, visibleEntries.Select(e => e.ToItem()).ToList(), false, _ => true,
                L("未发现可用应用", "No apps found"), generation);
            return;
        }

        var groups = ProgramShortcuts.BuildGroups(visibleEntries);
        if (_activeCategoryKey != null)
        {
            var group = groups.FirstOrDefault(g => string.Equals(g.Key, _activeCategoryKey, StringComparison.OrdinalIgnoreCase));
            if (group != null)
            {
                ShowGrid(true, $"{group.Title}   {group.Entries.Count}", allHelp, true,
                    group.Entries.Select(e => e.ToItem()).ToList(), false, _ => true,
                    L("未发现可用应用", "No apps found"), generation);
                return;
            }
            _activeCategoryKey = null;
            UpdateHeaderStyle();
        }

        _back.Visibility = Visibility.Collapsed;
        _section.Text = L($"应用分类   {groups.Count} 类 · {visibleEntries.Count} 个应用",
                          $"Categories   {groups.Count} groups · {visibleEntries.Count} apps");
        _help.Text = allHelp;
        UpdateAuxToggle(true);
        _scroll.Content = _cards;
        _cards.Children.Clear();
        foreach (var group in groups) _cards.Children.Add(CategoryCard(group, generation));
        _empty.Text = L("未发现可用应用", "No apps found");
        _empty.Visibility = groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateAuxToggle(bool visible)
    {
        int auxCount = _sourceEntries.Count(e => e.IsAuxiliary);
        if (!visible || (auxCount == 0 && !_showAux)) { _auxToggle.Visibility = Visibility.Collapsed; return; }
        _auxToggle.Visibility = Visibility.Visible;
        _auxToggle.Content = _showAux
            ? L($"隐藏辅助项 ({auxCount})", $"Hide auxiliary ({auxCount})")
            : L($"显示辅助项 ({auxCount})", $"Show auxiliary ({auxCount})");
        _auxToggle.Foreground = _showAux ? Blue : Muted;
    }

    private Border CategoryCard(AppCategoryGroup group, int generation)
    {
        var previewGrid = new UniformGrid { Rows = 2, Columns = 2, Width = 72, Height = 72 };
        foreach (var entry in group.Entries.Take(4))
        {
            var slot = new Grid { Width = 32, Height = 32, Margin = new Thickness(2), Children = { SmallPlaceholder(15) } };
            previewGrid.Children.Add(slot);
            _ = LoadIcon(slot, null, entry.Path, generation, margin: 1);
        }

        var previewBox = new Border
        {
            Width = 84, Height = 84, CornerRadius = new CornerRadius(14),
            Background = FolderBoxBg, BorderBrush = FolderBoxLine, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, Child = previewGrid,
        };
        var title = Text(group.Title, 13.5, bold: true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 8, 0, 2);
        var count = Text(L($"{group.Entries.Count} 个应用", $"{group.Entries.Count} apps"), 11.5, fg: Muted);
        count.HorizontalAlignment = HorizontalAlignment.Center;

        var card = new Border
        {
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { previewBox, title, count } },
            Tag = group, Height = 152, Margin = new Thickness(5), Padding = new Thickness(10, 10, 10, 8),
            CornerRadius = new CornerRadius(16), Background = CardBg, BorderBrush = CardLine,
            BorderThickness = new Thickness(1), Cursor = Cursors.Hand,
        };
        System.Windows.Automation.AutomationProperties.SetName(card, group.Title);
        card.MouseEnter += (_, _) => { card.Background = CardHover; card.BorderBrush = CardLineHover; };
        card.MouseLeave += (_, _) => { card.Background = CardBg; card.BorderBrush = CardLine; };
        card.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _activeCategoryKey = group.Key;
            _scroll.ScrollToTop();
            UpdateHeaderStyle();
            Refresh();
        };
        return card;
    }

    private Border AppTile(DockItem item, bool allowReorder, bool fromSource, int generation)
    {
        var art = new Grid { Width = 52, Height = 52 };
        bool system = IsSystemPath(item.Path);
        if (item.IsGroup) art.Children.Add(FolderThumbnail(item, generation));
        else if (system)
        {
            var icon = DockWindow.Artwork(item);
            if (icon is TextBlock glyph) { glyph.Foreground = Blue; glyph.Effect = null; }
            art.Children.Add(icon);
        }
        else art.Children.Add(SmallPlaceholder(24));

        var caption = Text(item.Name, 12);
        caption.TextAlignment = TextAlignment.Center;
        caption.Margin = new Thickness(4, 6, 4, 0);

        var tile = new Border
        {
            Child = new StackPanel { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Children = { art, caption } },
            Tag = item, Height = 96, Background = Brushes.Transparent, Margin = new Thickness(2),
            Padding = new Thickness(2, 6, 2, 4), CornerRadius = new CornerRadius(14), Cursor = Cursors.Hand,
            ToolTip = item.IsGroup ? $"{item.Name} ({item.Children?.Count ?? 0})" : item.Name + "\n" + item.Path,
            Opacity = item.IsMissing ? .55 : 1,
        };
        System.Windows.Automation.AutomationProperties.SetName(tile, item.Name);
        if (!item.IsGroup && !system) _ = LoadIcon(art, tile, item.Path, generation, margin: 3);

        tile.MouseEnter += (_, _) => tile.Background = Pale;
        tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;

        Point? start = null;
        tile.MouseLeftButtonDown += (_, e) => { start = e.GetPosition(tile); tile.CaptureMouse(); e.Handled = true; };
        tile.LostMouseCapture += (_, _) => start = null;
        tile.MouseMove += (_, e) =>
        {
            if (start == null || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(tile) - start.Value).Length < 6) return;
            tile.ReleaseMouseCapture();
            _drag = allowReorder ? item : null;
            try { _dock.DragCatalogItem(tile, item); }
            finally { _drag = null; }
        };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            if (start == null) return;
            tile.ReleaseMouseCapture();
            e.Handled = true;
            Open(item, fromSource);
        };
        tile.MouseRightButtonUp += (_, e) => { e.Handled = true; MenuFor(item, tile, fromSource); };
        if (allowReorder) BindDrop(tile, item);
        return tile;
    }

    private UIElement FolderThumbnail(DockItem folder, int generation)
    {
        var leaves = DockTree.Leaves(folder.Children ?? new List<DockItem>()).Take(4).ToList();
        var box = new Border
        {
            Width = 52, Height = 52, CornerRadius = new CornerRadius(14),
            Background = FolderBoxBg, BorderBrush = FolderBoxLine, BorderThickness = new Thickness(1), Padding = new Thickness(4),
        };
        if (leaves.Count == 0)
        {
            box.Child = SettingsTheme.IconGlyph("\uE8B7", 28, Blue);
            return box;
        }

        var mini = new UniformGrid { Rows = 2, Columns = 2 };
        foreach (var child in leaves)
        {
            var slot = new Grid { Width = 20, Height = 20, Margin = new Thickness(1) };
            if (IsSystemPath(child.Path))
            {
                var icon = DockWindow.Artwork(child);
                if (icon is TextBlock g) { g.FontSize = 14; g.Foreground = Blue; g.Effect = null; }
                slot.Children.Add(icon);
            }
            else
            {
                slot.Children.Add(SmallPlaceholder(11));
                _ = LoadIcon(slot, null, child.Path, generation, margin: 0);
            }
            mini.Children.Add(slot);
        }
        box.Child = mini;
        return box;
    }

    private static TextBlock SmallPlaceholder(double size) => SettingsTheme.IconGlyph("\uE8A5", size, Muted);

    // 仅在后台读取图标，过期代次不覆盖新页面。
    private async Task LoadIcon(Grid art, Border? tile, string path, int generation, double margin)
    {
        await IconSlots.WaitAsync();
        try
        {
            if (generation != _generation) return;
            var entry = new DockItem { Path = path };
            var icon = await Task.Run(() =>
            {
                entry.RefreshAvailability();
                return entry.IsMissing ? null : IconService.GetIcon(ShortcutExport.Resolve(path));
            });
            if (Dispatcher.HasShutdownStarted) return;
            await Dispatcher.InvokeAsync(() =>
            {
                if (generation != _generation) return;
                if (tile != null) tile.Opacity = entry.IsMissing ? .55 : 1;
                if (icon?.IsFrozen != true) return;
                art.Children.Clear();
                art.Children.Add(new Image { Source = icon, Margin = new Thickness(margin), Stretch = Stretch.Uniform });
            });
        }
        catch (Exception ex) { LogService.Warn("应用中心图标读取失败：" + ex.Message); }
        finally { IconSlots.Release(); }
    }

    private void BindDrop(Border tile, DockItem target)
    {
        tile.AllowDrop = true;
        void Handle(DragEventArgs e, bool drop)
        {
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            if (_drag == null || _drag == target || !_dock.IsCatalogDrag) return;
            double x = e.GetPosition(tile).X / Math.Max(1, tile.ActualWidth);
            bool merge = x > .28 && x < .72;
            e.Effects = DragDropEffects.Copy;
            if (!drop)
            {
                tile.BorderBrush = Blue;
                tile.BorderThickness = merge ? new Thickness(2) : new Thickness(x < .5 ? 3 : 0, 0, x < .5 ? 0 : 3, 0);
                return;
            }
            tile.BorderThickness = new Thickness(0);
            Move(_drag, CurrentMine, CurrentMine.IndexOf(target) + (x < .5 ? 0 : 1), merge ? target : null);
        }
        tile.DragOver += (_, e) => Handle(e, false);
        tile.DragLeave += (_, _) => tile.BorderThickness = new Thickness(0);
        tile.Drop += (_, e) => Handle(e, true);
    }

    private void Move(DockItem item, List<DockItem> dest, int index, DockItem? merge = null)
    {
        if (AppCatalog.Parent(_dock.Catalog, item) is { } source)
            _dock.ChangeCatalog(() => DockTree.Move(source, item, dest, index, merge, T("group.default")));
    }

    private void MenuFor(DockItem item, Border tile, bool fromSource)
    {
        var menu = new ContextMenu();
        void Add(string title, Action action) => DockWindow.Option(menu, title, action);
        void Disabled(string title) => menu.Items.Add(new MenuItem { Header = title, IsEnabled = false });

        if (fromSource)
        {
            Add(L("打开", "Open"), () => Open(item, true));
            if (_dock.FindPin(item.Path) == null) Add(L("固定到主栏", "Pin to Dock"), () => _dock.PinFromCatalog(item));
            else Disabled(L("已固定到主栏", "Already pinned"));
            if (!AppCatalog.ContainsPath(_dock.Catalog, item.Path))
                Add(L("加入我的应用", "Add to My Apps"), () => _dock.AddToCatalog(_dock.Catalog, new[] { new DockItem { Name = item.Name, Path = item.Path } }));
            else Disabled(L("已在我的应用中", "In My Apps"));
            menu.Items.Add(new Separator());
            Add(L("刷新应用列表", "Refresh list"), () => _ = EnsureSourceLoadedAsync(force: true));
        }
        else
        {
            var source = AppCatalog.Parent(_dock.Catalog, item);
            if (source == null) return;
            Add(L("打开", "Open"), () => Open(item, false));
            if (item.IsGroup || _dock.FindPin(item.Path) == null) Add(L("固定到主栏", "Pin to Dock"), () => _dock.PinFromCatalog(item));
            else Disabled(L("已固定", "Already pinned"));
            Add(L("重命名", "Rename"), () => Dialog(() => _dock.Rename(item, owner: this)));
            if (source.IndexOf(item) > 0) Add(L("移到最前", "Move to front"), () => Move(item, source, 0));
            if (source != _dock.Catalog) Add(L("移到应用中心首页", "Move to top level"), () => Move(item, _dock.Catalog, 0));
            var groups = new MenuItem { Header = L("移入文件夹", "Move to folder") };
            foreach (var group in source.Where(i => i.IsGroup && i != item))
            {
                var option = new MenuItem { Header = group.Name };
                option.Click += (_, _) => Move(item, group.Children!, group.Children!.Count);
                groups.Items.Add(option);
            }
            if (groups.HasItems) menu.Items.Add(groups);
            menu.Items.Add(new Separator());
            if (!item.IsGroup && item.IsMissing)
            {
                int missingCount = DockTree.Leaves(_dock.Catalog).Count(i => i.IsMissing);
                if (missingCount > 1)
                    Add(L($"清理全部失效项（{missingCount}）", $"Clean up all missing items ({missingCount})"),
                        () => _dock.ChangeCatalog(() => AppCatalog.RemoveMissing(_dock.Catalog)));
            }
            if (item.IsGroup)
            {
                Add(L("解散文件夹", "Dissolve folder"), () => _dock.ChangeCatalog(() => DockTree.Dissolve(source, item)));
                Add(L("仅从应用中心移除该分组", "Remove folder from App Center"), () =>
                {
                    bool ok = false;
                    Dialog(() => ok = MessageBox.Show(this,
                        L($"从「我的应用」移除分组「{item.Name}」？主栏固定与磁盘文件都会保留。",
                          $"Remove folder \"{item.Name}\" from My Apps? Dock pins and files are kept."),
                        L("应用中心", "App Center"), MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK);
                    if (ok) _dock.ChangeCatalog(() => source.Remove(item));
                });
            }
            else Add(L("仅从应用中心移除", "Remove from App Center only"), () => _dock.ChangeCatalog(() => source.Remove(item)));
        }

        ShowContextMenu(menu, tile, PlacementMode.MousePoint);
    }
}
