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
using TuckDock.Models;
using TuckDock.Services;
using static TuckDock.Services.Strings;

namespace TuckDock.Views;

internal sealed class FolderWindow : Window
{
    private readonly DockWindow _dock;
    private readonly DockItem _group;
    private readonly HoverMotion _hover;
    private bool _closing, _nameMenu;
    internal bool IsClosing => _closing;
    private OutsideClickMonitor? _monitor;
    private readonly TextBlock _title = new() { FontSize = 17, FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(10, 6, 6, 14), TextTrimming = TextTrimming.CharacterEllipsis, Cursor = Cursors.IBeam };
    private readonly TextBox _name = new() { Name = "FolderName", FontSize = 16, MaxLength = 48, Padding = new Thickness(6, 3, 4, 3),
        Visibility = Visibility.Collapsed, Margin = new Thickness(2, 1, 6, 8) };
    private readonly Button _edit = new() { Name = "EditName", Width = 28, Height = 26, VerticalAlignment = VerticalAlignment.Top,
        BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Brushes.SlateGray,
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Margin = new Thickness(0, 3, 6, 0), Cursor = Cursors.Hand };
    internal DockItem Group => _group;
    private readonly WrapPanel _grid = new() { Background = Brushes.Transparent, MinHeight = 80 };

    private readonly bool _overflow;

    internal FolderWindow(DockWindow dock, DockItem group, bool overflow = false)
    {
        _overflow = overflow;
        _dock = dock;
        _hover = new HoverMotion(_grid, true);
        _grid.MouseMove += (_, e) => {
            if (!_closing && !_dock.Editing && e.LeftButton == MouseButtonState.Released) _hover.PointAt(e.GetPosition(_grid));
        };
        _grid.MouseLeave += (_, _) => _hover.Leave();
        MouseRightButtonUp += (_, e) => {
            if (e.Handled || _overflow || _closing) return;
            e.Handled = true;
            ShowCreateMenu();
        };
        _group = group;
        Owner = dock;
        Topmost = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Width = 374;
        SizeToContent = SizeToContent.Height;
        _title.Text = group.Name;
        _title.ToolTip = L("单击重命名", "Click to rename");
        _title.MouseLeftButtonDown += (_, e) => { e.Handled = true; BeginRename(); };
        _edit.Click += (_, _) => { if (EditingName) FinishRename(true); else BeginRename(); };
        UpdateAction();
        _name.ContextMenuOpening += (_, _) => _nameMenu = true;
        _name.ContextMenuClosing += (_, _) => _nameMenu = false;
        _name.LostKeyboardFocus += (_, e) => { if (!_nameMenu && e.NewFocus != _edit) FinishRename(true); };
        PreviewMouseDown += (_, _) => { if (!_name.IsMouseOver && !_edit.IsMouseOver) FinishRename(true); };
        PreviewKeyDown += (_, e) => {
            if (!EditingName || e.Key is not (Key.Escape or Key.Enter)) return;
            e.Handled = true;
            FinishRename(e.Key == Key.Enter);
        };
        var close = new Button {
            Name = "CloseFolder", Content = "×", Width = 26, Height = 26, FontSize = 18,
            Background = new SolidColorBrush(Color.FromRgb(222, 229, 240)), BorderThickness = new Thickness(0),
            Foreground = Brushes.DarkSlateGray, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 5, 0),
            Clip = new EllipseGeometry(new Point(13, 13), 13, 13), ToolTip = L("关闭文件夹", "Close folder")
        };
        System.Windows.Automation.AutomationProperties.SetName(close, (string)close.ToolTip);
        close.Click += (_, _) => Dismiss();
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_edit, 1);
        Grid.SetColumn(close, 2);
        header.Children.Add(_title);
        header.Children.Add(_name);
        header.Children.Add(_edit);
        header.Children.Add(close);
        var panel = new StackPanel();
        panel.Children.Add(header);
        panel.Children.Add(new ScrollViewer { Content = _grid, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = new Border { Background = new SolidColorBrush(Color.FromArgb(246, 239, 244, 252)),
            Padding = new Thickness(14), CornerRadius = new CornerRadius(22), Child = panel };
        if (overflow)
        {
            _title.Cursor = Cursors.Arrow;
            _title.ToolTip = null;
            _edit.Visibility = Visibility.Collapsed;
            close.ToolTip = L("收起更多", "Close More");
            System.Windows.Automation.AutomationProperties.SetName(close, (string)close.ToolTip);
        }
        else dock.AcceptDrops(_grid, group.Children!);
        Refresh();
        SizeChanged += (_, _) => {
            Left = Math.Max(6, Math.Min(SystemParameters.PrimaryScreenWidth - Width - 6, dock.FolderCenter(group) - Width / 2));
            Top = Math.Max(0, dock.Top + ((FrameworkElement)dock.Content).Margin.Top - ActualHeight - 10);
        };
        Loaded += (_, _) => { if (!_closing) Animate(true); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Dismiss(); };
        SourceInitialized += (_, _) => _monitor = new OutsideClickMonitor(
            new WindowInteropHelper(this).Handle, new WindowInteropHelper(_dock).Handle, OutsideClick)
            { PreviewHandle = () => _dock.PreviewHandle };
        Closed += (_, _) => _monitor?.Dispose();
        Deactivated += (_, _) => {
            // 从资源管理器拖入时，失焦会早于 DragEnter，等松手后再判断落点。
            if (_monitor?.Registered == true &&
                (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed)) return;
            OutsideClick();
        };
    }

    private void OutsideClick()
    {
        if (!_dock.Editing && !_nameMenu) Dismiss();
    }

    private void ShowCreateMenu()
    {
        var menu = new ContextMenu();
        var create = new MenuItem { Header = L("新建", "New") };
        _dock.FillNewMenu(_group, create.Items);
        menu.Items.Add(create);
        DockWindow.Option(menu, L("打开桌面", "Open Desktop"), () =>
            ItemLauncher.Open(new DockItem { Name = "Desktop", Path = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) }));
        _dock.ShowMenu(menu, _grid);
    }

    private bool EditingName => _name.Visibility == Visibility.Visible;

    private void UpdateAction()
    {
        _edit.Content = EditingName ? "\uE73E" : "\uE70F";
        _edit.ToolTip = EditingName ? L("保存名称", "Save name") : L("重命名", "Rename");
        System.Windows.Automation.AutomationProperties.SetName(_edit, (string)_edit.ToolTip);
    }

    internal void BeginRename()
    {
        if (_overflow) return;
        _title.Visibility = Visibility.Collapsed;
        _name.Text = _group.Name;
        _name.Visibility = Visibility.Visible;
        _name.Focus();
        _name.SelectAll();
        UpdateAction();
    }

    private void FinishRename(bool save)
    {
        if (!EditingName) return;
        string value = _name.Text.Trim();
        _name.Visibility = Visibility.Collapsed;
        _title.Visibility = Visibility.Visible;
        if (save && value.Length != 0 && value != _group.Name) _dock.RenameGroup(_group, value);
        _title.Text = _group.Name;
        UpdateAction();
    }

    internal void Dismiss()
    {
        if (_closing || !IsVisible) return;
        _closing = true;
        _dock.ClosePreview();
        _monitor?.Dispose();
        _hover.Reset();
        FinishRename(true);
        IsHitTestVisible = false;
        Animate(false);
    }

    private void Animate(bool opening)
    {
        AnimatePanel(this, _dock.Settings, opening);
    }

    internal static void AnimatePanel(Window window, AppSettings settings, bool opening)
    {
        if (!settings.Motion || !SystemParameters.ClientAreaAnimation) { if (!opening) window.Close(); return; }
        var body = (FrameworkElement)window.Content;
        var scale = new ScaleTransform();
        body.RenderTransformOrigin = new Point(.5, 1);
        body.RenderTransform = scale;
        var duration = TimeSpan.FromMilliseconds(opening ? 150 : 120);
        var zoom = new DoubleAnimation(opening ? .95 : 1, opening ? 1 : .95, duration)
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        var fade = new DoubleAnimation(opening ? 0 : body.Opacity, opening ? 1 : 0, duration);
        if (!opening) fade.Completed += (_, _) => { if (window.IsVisible) window.Close(); };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
        body.BeginAnimation(OpacityProperty, fade);
    }

    internal void ClearHover() => _hover.Reset();

    internal void Refresh()
    {
        _title.Text = _group.Name;
        _grid.Children.Clear();
        var entries = _overflow ? _dock.OverflowTiles() : _group.Children!.Select(i => (i, _dock.Tile(i, _group.Children!)));
        foreach (var (child, tile) in entries)
        {
            tile.Width = tile.Height = 52;
            DockPanel.PrepareTile(tile);
            _dock.SyncTileAlert(tile, child, _overflow);
            var column = new StackPanel { Width = 81, Height = 86 };
            column.Children.Add(tile);
            column.Children.Add(new TextBlock { Text = child.Name, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4) });
            _grid.Children.Add(column);
        }
        _hover.Bind(_grid.Children.OfType<StackPanel>().Select(c => (Border)c.Children[0]), _dock.Settings, 81, .12, 2);
        if (_grid.Children.Count == 0) _grid.Children.Add(new TextBlock { Text = L("拖到这里添加应用", "Drop apps here"), Margin = new Thickness(10) });
    }

    internal void RefreshAlerts()
    {
        foreach (var column in _grid.Children.OfType<StackPanel>())
        {
            if (column.Children.Count == 0 || column.Children[0] is not Border tile) continue;
            if (tile.Tag is DockItem item) _dock.SyncTileAlert(tile, item, _overflow);
            else if (tile.Tag is string path) _dock.SyncTileAlert(tile, new DockItem { Path = path }, true);
        }
    }
}
