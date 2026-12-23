using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using TuckDock.Models;
using TuckDock.Services;
using static TuckDock.Services.Strings;

namespace TuckDock.Views;

public partial class DockWindow
{
    internal IEnumerable<DockItem> PinnedApps => DockTree.Leaves(_items).Where(i =>
        i.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
        i.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase));

    internal IReadOnlyList<DockItem> Recent => _config.Recent;
    internal void ClearRecent() => Edit(() => _config.Recent.Clear(), false);

    internal DockItem? FindPin(string path)
    {
        var resolved = ShortcutExport.Resolve(path);
        return DockTree.Leaves(_items).FirstOrDefault(i =>
            string.Equals(ShortcutExport.Resolve(i.Path), resolved, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>定位已固定条目所在的容器列表与所属文件夹名（位于主栏顶层时 folderName 为 null）。</summary>
    internal (List<DockItem>? ParentList, string? FolderName) LocatePin(DockItem target)
    {
        (List<DockItem>?, string?) Walk(List<DockItem> list, string? folderName)
        {
            if (list.Contains(target)) return (list, folderName);
            foreach (var item in list)
            {
                if (item.Children is { } children)
                {
                    var found = Walk(children, item.Name);
                    if (found.Item1 != null) return found;
                }
            }
            return (null, null);
        }
        return Walk(_items, null);
    }

    /// <summary>查找指定列表对应的顶层/嵌套文件夹名（主栏顶层返回 null）。</summary>
    internal string? FolderNameForList(List<DockItem> targetList)
    {
        if (targetList == _items) return null;
        string? Walk(List<DockItem> list)
        {
            foreach (var item in list)
            {
                if (item.Children == targetList) return item.Name;
                if (item.Children is { } children && Walk(children) is { } nested) return nested;
            }
            return null;
        }
        return Walk(_items);
    }

    private void ForgetPin(string path)
    {
        var resolved = ShortcutExport.Resolve(path);
        _config.Recent.RemoveAll(r => !r.IsGroup && string.Equals(ShortcutExport.Resolve(r.Path),
            resolved, StringComparison.OrdinalIgnoreCase));
    }

    internal void TogglePin(DockItem item)
    {
        var pin = FindPin(item.Path);
        if (pin == null)
        {
            Edit(() => {
                ForgetPin(item.Path);
                _items.Add(item);
            });
            return;
        }
        if (AppCatalog.Parent(_items, pin) is { } list) Unpin(list, pin);
    }

    internal void NewGroup() => Rename(new DockItem { Name = T("group.default"), Children = new() }, true);

    private static OpenFileDialog FilePicker(bool multiple) => new() {
        Title = L("选择应用或快捷方式", "Choose an app or shortcut"),
        Filter = L("程序和快捷方式|*.exe;*.lnk;*.url|所有文件|*.*", "Apps and shortcuts|*.exe;*.lnk;*.url|All files|*.*"),
        Multiselect = multiple, DereferenceLinks = false, CheckFileExists = true
    };

    internal void AddFiles(Window owner, List<DockItem>? group = null)
    {
        var picker = FilePicker(true);
        if (picker.ShowDialog(owner) == true)
        {
            var destination = group ?? _items;
            Import(picker.FileNames, destination, destination.Count, null);
        }
    }

    internal void AddDirectory(string path) => Import(new[] { path }, _items, _items.Count, null);

    internal void RestorePin(Window owner, DockItem record)
    {
        if (!Recent.Contains(record)) return;
        var copy = DockTree.Snapshot(new[] { record });
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool conflict = false;
        foreach (var leaf in DockTree.Leaves(copy))
        {
            leaf.RefreshAvailability();
            if (leaf.IsMissing)
            {
                var answer = MessageBox.Show(owner, L($"找不到「{leaf.Name}」。选“是”定位文件，选“否”定位文件夹。取消可保留原记录。",
                    $"Missing {leaf.Name}. Yes selects a file, No selects a folder. Cancel keeps the record."),
                    "TuckDock", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (answer == MessageBoxResult.Yes)
                {
                    var picker = FilePicker(false);
                    if (picker.ShowDialog(owner) != true) return;
                    leaf.Path = picker.FileName;
                }
                else if (answer == MessageBoxResult.No)
                {
                    if (SettingsWindow.SelectDirectory(owner) is not { } folder) return;
                    leaf.Path = folder;
                }
                else return;
                leaf.RefreshAvailability();
            }
            if (FindPin(leaf.Path) is { } pin) { conflict = true; leaf.Path = pin.Path; }
            if (!paths.Add(ShortcutExport.Resolve(leaf.Path))) { Warn(L("组内有重复目标，请重新选择。","Duplicate in folder.")); return; }
        }
        if (conflict && MessageBox.Show(owner, L("这些入口中有已固定的项目。将它们移回恢复的布局？",
            "Move existing pins into the restored layout?"), "TuckDock", MessageBoxButton.OKCancel,
            MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        Edit(() => {
            DockTree.Repin(_items, _config.Recent, record, copy[0]);
            foreach (string path in paths) ForgetPin(path);
        });
    }
}
