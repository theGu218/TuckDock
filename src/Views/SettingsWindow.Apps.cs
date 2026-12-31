using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TuckDock.Models;
using TuckDock.Services;
using static TuckDock.Services.Strings;
using Forms = System.Windows.Forms;

namespace TuckDock.Views;

public sealed partial class SettingsWindow
{
    private sealed class PickerOwner(Window window) : Forms.IWin32Window
    {
        public IntPtr Handle => new System.Windows.Interop.WindowInteropHelper(window).Handle;
    }

    internal static string? SelectDirectory(Window owner)
    {
        using var picker = new Forms.FolderBrowserDialog { Description = L("选择文件夹", "Select a folder"), ShowNewFolderButton = false };
        return picker.ShowDialog(new PickerOwner(owner)) == Forms.DialogResult.OK ? picker.SelectedPath : null;
    }

    private void ApplicationPage()
    {
        Button Command(string label, Action action, bool subtle = false)
        {
            var button = _skin.StyledButton(label, () => {
                double position = _body.VerticalOffset;
                action();
                Build(4);
                _body.ScrollToVerticalOffset(position);
            }, subtle: subtle, margin: new Thickness(0, 3, 6, 3));
            button.Padding = new Thickness(11, 5, 11, 5);
            return button;
        }

        UIElement AppRow(DockItem item, bool history)
        {
            bool pinned = !history && _dock.FindPin(item.Path) != null;
            var action = history
                ? Command(L("恢复", "Restore"), () => _dock.RestorePin(this, item))
                : Command(pinned ? L("取消固定", "Unpin") : L("＋ 固定", "+ Pin"), () => _dock.TogglePin(item), pinned);
            action.Margin = new Thickness(0);
            System.Windows.Automation.AutomationProperties.SetName(action, $"{action.Content} {item.Name}");

            var icon = DockWindow.Artwork(item);
            if (icon is TextBlock glyph) { glyph.Foreground = _blue; glyph.Effect = null; }
            var label = _skin.Label(item.Name + (item.IsGroup ? $"  ({item.Children!.Count})" : ""),
                13.5, _ink, ellipsis: true, margin: new Thickness(8, 0, 8, 0));
            label.ToolTip = item.IsGroup ? item.Name : item.Path;

            var row = new Grid { Name = history ? "RecentRow" : "SystemRow", Margin = new Thickness(14, 7, 14, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(action, 2);
            row.Children.Add(action);
            row.Children.Add(new Viewbox { Width = 24, Height = 24, Child = icon });
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            return row;
        }

        _page.Children.Add(new WrapPanel
        {
            Margin = new Thickness(0, 0, 0, 8),
            Children = {
                Command(L("＋ 添加应用或快捷方式", "+ Add apps or shortcuts"), () => _dock.AddFiles(this)),
                Command(L("添加文件夹", "Add folder"), () => { if (SelectDirectory(this) is { } path) _dock.AddDirectory(path); }, subtle: true),
                Command(L("新建分组", "New group"), _dock.NewGroup, subtle: true),
            },
        });

        var apps = _dock.PinnedApps.ToArray();
        if (apps.Length > 0)
        {
            Section("应用启动方式", "Launch behavior");
            var target = new ComboBox { ItemsSource = apps, DisplayMemberPath = "Name", Width = 196, Padding = new Thickness(8, 5, 8, 5), Style = _skin.ComboStyle };
            var mode = new ComboBox
            {
                Name = "LaunchMode", Width = 196, Padding = new Thickness(8, 5, 8, 5), Style = _skin.ComboStyle,
                ItemsSource = new[] { L("智能唤起", "Smart"), L("优先复用已有实例", "Reuse existing"), L("始终请求启动", "Always launch") },
            };
            string key = "";
            target.SelectionChanged += (_, _) => {
                if (target.SelectedItem is not DockItem item) return;
                key = _dock.AppPath(item);
                target.ToolTip = item.Path;
                mode.SelectedIndex = (int)_prefs.ModeFor(key);
                mode.IsEnabled = key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            };
            mode.SelectionChanged += (_, _) => {
                if (mode.SelectedIndex < 0 || (int)_prefs.ModeFor(key) == mode.SelectedIndex) return;
                _prefs.SetLaunchMode(key, (LaunchMode)mode.SelectedIndex);
                _dock.SavePreferences(L("应用启动方式", "Launch behavior"));
            };
            target.SelectedIndex = 0;
            Card(
                _skin.CardRow(L("选择已固定应用", "Pinned app"), null, target),
                _skin.CardRow(L("点击图标时", "On click"),
                    L("常驻托盘的软件（如代理工具）建议选“优先复用已有实例”。", "Choose Reuse for tray apps to avoid launching duplicates."), mode));
        }

        Section("最近取消固定", "Recently unpinned");
        if (_dock.Recent.Count == 0)
        {
            Card(_skin.CardRow(L("暂无记录", "No history yet"),
                L("最近取消固定的 30 项会保存在本机，可整组一键恢复。", "Up to 30 recently unpinned items stay here for quick restore."),
                new TextBlock()));
        }
        else
        {
            Card(_dock.Recent.Select(item => AppRow(item, true)).ToArray());
            var clear = Command(L("清空记录", "Clear history"), () => {
                if (MessageBox.Show(this, L("清空取消固定记录？保留所有实际文件。", "Clear unpin history? All files are kept."),
                    "TuckDock", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
                    _dock.ClearRecent();
            }, true);
            clear.HorizontalAlignment = HorizontalAlignment.Left;
            _page.Children.Add(clear);
        }

        Section("系统应用和文件夹", "System apps & folders");
        Card(SystemPins.List().Select(item => AppRow(item, false)).ToArray());
    }
}
