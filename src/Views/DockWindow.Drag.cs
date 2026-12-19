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

public partial class DockWindow
{
    private List<DockItem>? _undo;
    private List<DockItem>? _undoRecent;
    private List<DockItem>? _undoCatalog;
    private DockItem? _dragged;
    private List<DockItem>? _source;
    private Border? _hint;
    private DateTime _hover;
    internal bool Editing => _dragged != null || _catalogDrag != null || _menu;
    private bool _center;
    private readonly List<(string From, string To)> _moves = new();

    private void UndoLastEdit()
    {
        if (_undo == null) return;
        _folder?.Close();
        Edit(() => {
            _items.Clear(); _items.AddRange(_undo);
            _config.Recent.Clear(); _config.Recent.AddRange(_undoRecent!);
            _config.Catalog.Clear(); _config.Catalog.AddRange(_undoCatalog!);
        }, undoable: false, restoreSnapshot: true);
    }

    // 保存失败时还原内存树，并尽力将本次收纳的快捷方式移回原位。
    private void Edit(Action update, bool undoable = true, bool refreshFolder = true, bool restoreSnapshot = false)
    {
        var before = DockTree.Snapshot(_items);
        var history = DockTree.Snapshot(_config.Recent);
        var catalog = DockTree.Snapshot(_config.Catalog);
        _moves.Clear();
        try
        {
            update();
            foreach (var move in _moves) AppCatalog.Relocate(_config.Catalog, move.From, move.To);
            if (!restoreSnapshot) _config.IncludeNewPins(before, _items);
            _config.Save(_items);
            _undo = undoable && _moves.Count == 0 ? before : null;
            _undoRecent = _undo == null ? null : history;
            _undoCatalog = _undo == null ? null : catalog;
        }
        catch (Exception ex)
        {
            _items.Clear();
            _items.AddRange(before);
            _config.Recent.Clear();
            _config.Recent.AddRange(history);
            _config.Catalog.Clear();
            _config.Catalog.AddRange(catalog);
            _undo = _undoRecent = _undoCatalog = null;
            foreach (var move in _moves.AsEnumerable().Reverse())
            {
                try { File.Move(move.To, move.From); }
                catch (Exception rollback) { Warn(rollback.Message + "\n" + move.To); }
            }
            _folder?.Close();
            refreshFolder = true;
            Warn(ex.Message);
        }
        _moves.Clear();
        _appCenter?.Refresh();
        if (!refreshFolder) return;
        RenderDock();
        _folder?.Refresh();
    }

    private void Dissolve(List<DockItem> list, DockItem item)
    {
        if (_folder?.Group == item) _folder.Close();
        Edit(() => DockTree.Dissolve(list, item));
    }

    private void Unpin(List<DockItem> list, DockItem item)
    {
        string prompt = item.IsGroup ? L("取消固定整个文件夹？可在“应用管理”中恢复。已收纳的快捷方式将还原到桌面。",
            "Unpin this folder? Restore it in Apps. Collected shortcuts will return to the desktop.") :
            string.Format(T("dock.remove.confirm"), item.Name);
        if (MessageBox.Show(prompt, "TuckDock", MessageBoxButton.OKCancel, MessageBoxImage.Question,
            MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        if (_folder?.Group == item) _folder.Close();
        var restoring = DockTree.Leaves(new[] { item })
            .Where(l => !l.IsGroup && _store.Stored(l.Path) && File.Exists(l.Path))
            .Select(l => (Leaf: l, OldPath: l.Path)).ToList();
        Edit(() => DockTree.Unpin(list, item, _config.Recent, _store, _moves));
        var restoredPaths = new List<string>();
        foreach (var (leaf, oldPath) in restoring)
        {
            if (_store.Stored(leaf.Path) || !File.Exists(leaf.Path)) continue;
            ForgetCollectedShortcut(oldPath);
            restoredPaths.Add(leaf.Path);
        }
        if (restoredPaths.Count > 0) MarkDesktopPathsSeen(restoredPaths);
    }

    private void Export(DockItem item)
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (_store.Stored(item.Path))
        {
            string old = item.Path;
            string? restored = null;
            Edit(() => {
                item.Path = _store.Restore(old);
                restored = item.Path;
                _moves.Add((old, item.Path));
            });
            if (restored != null && !_store.Stored(restored) && File.Exists(restored))
            {
                ForgetCollectedShortcut(old);
                MarkDesktopPathsSeen(new[] { restored });
            }
        }
        else
        {
            try
            {
                string created = ShortcutExport.Write(item, desktop);
                if (File.Exists(created)) MarkDesktopPathsSeen(new[] { created });
            }
            catch (Exception ex) { Warn(ex.Message); }
        }
    }

    private void Import(string[] paths, List<DockItem> dest, int index, DockItem? target)
    {
        var files = paths.Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathRooted(p) &&
            FindPin(p) == null).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0) { System.Media.SystemSounds.Beep.Play(); return; }
        var collected = new List<(string DesktopPath, string StoredPath)>();
        Edit(() => {
            if (target != null)
            {
                if (target.Children == null)
                {
                    var group = new DockItem { Name = T("group.default"), Children = new() { target } };
                    dest[dest.IndexOf(target)] = group;
                    target = group;
                }
                dest = target.Children!;
                index = dest.Count;
            }
            foreach (string file in files)
            {
                ForgetPin(file);
                string path = Settings.Collect ? _store.Collect(file) : file;
                if (path != file)
                {
                    _moves.Add((file, path));
                    collected.Add((file, path));
                }
                string name = Directory.Exists(path) ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
                var item = new DockItem { Name = string.IsNullOrWhiteSpace(name) ? path : name.Trim(), Path = path };
                item.RefreshAvailability();
                dest.Insert(Math.Min(index++, dest.Count), item);
            }
        });
        foreach (var (desktopPath, storedPath) in collected)
        {
            // 保存失败时 Edit 会把文件移回桌面；确认文件确实已在收纳目录后才记录映射。
            if (!File.Exists(desktopPath) && File.Exists(storedPath) && _store.Stored(storedPath))
                RememberCollectedShortcut(desktopPath, storedPath);
        }
    }

    /// <summary>
    /// 把一个 Dock 条目拖到“真实文件夹”条目上时，不再新建虚拟分组，而是把磁盘上的文件 / 文件夹
    /// 真正移动进该目录（归档）。重名时自动追加序号；失败返回 false 并提示原因。
    /// </summary>
    private bool TryArchive(DockItem dragged, DockItem target)
    {
        string from = ShortcutExport.Resolve(dragged.Path);
        string dir = ShortcutExport.Resolve(target.Path);
        if (!Path.IsPathRooted(from) || !Path.IsPathRooted(dir) || !Directory.Exists(dir)) return false;
        bool fromDir = Directory.Exists(from);
        if (!fromDir && !File.Exists(from)) return false;
        string fullDir = Path.GetFullPath(dir).TrimEnd('\\');
        string fullFrom = Path.GetFullPath(from).TrimEnd('\\');
        if (!DesktopDeleteGuard.CanArchiveSource(fullFrom, fromDir)) return false;
        // 已经在该目录里，或者把文件夹拖进它自己的子目录：交给原来的分组逻辑/忽略
        if (string.Equals(Path.GetDirectoryName(fullFrom), fullDir, StringComparison.OrdinalIgnoreCase)) return false;
        if (fromDir && (fullDir + "\\").StartsWith(fullFrom + "\\", StringComparison.OrdinalIgnoreCase)) return false;
        string name = Path.GetFileName(fullFrom);
        if (string.IsNullOrWhiteSpace(name)) return false;
        string dest = ShortcutStore.Available(dir, name);
        try
        {
            if (fromDir) Directory.Move(fullFrom, dest);
            else
            {
                try { File.Move(fullFrom, dest); }
                catch (IOException) { File.Copy(fullFrom, dest); File.Delete(fullFrom); }
            }
        }
        catch (Exception ex)
        {
            Warn(L($"归档失败：{ex.Message}", $"Archive failed: {ex.Message}"));
            return false;
        }
        LogService.Info($"已归档 {dragged.Name} → {dest}");
        Edit(() => { _source?.Remove(dragged); }, undoable: false);
        return true;
    }

    private void BeginDrag(Border tile, DockItem item, List<DockItem> list)
    {
        _dragged = item;
        _source = list;
        _panel.ClearPointer();
        _folder?.ClearHover();
        string? temp = null;
        try
        {
            var data = new DataObject();
            data.SetData("TuckDock.Internal", "item");
            if (!item.IsGroup && !item.IsMissing)
            {
                try
                {
                    string path = item.Path;
                    if (!ShortcutStore.IsShortcut(path))
                    {
                        string dir = Path.Combine(Path.GetTempPath(), "TuckDock-" + Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(dir);
                        temp = ShortcutExport.Write(item, dir);
                        path = temp;
                    }
                    data.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
                }
                catch (Exception ex) { LogService.Warn("无法生成外拖副本 " + ex.Message); }
            }
            // 仅允许复制到外部，内部排序直接由树模型处理。
            DragDrop.DoDragDrop(tile, data, DragDropEffects.Copy);
        }
        catch (Exception ex) { Warn(ex.Message); }
        finally
        {
            _dragged = null;
            _source = null;
            ClearHint();
            if (temp != null)
            {
                try { File.Delete(temp); Directory.Delete(Path.GetDirectoryName(temp)!); }
                catch (IOException ex) { LogService.Warn(ex.Message); }
                catch (UnauthorizedAccessException ex) { LogService.Warn(ex.Message); }
            }
        }
    }

    private void ClearHint()
    {
        if (_hint != null)
        {
            _hint.BorderThickness = new Thickness(0);
            _hint.Background = DockPanel.HitSurface;
            _hint = null;
        }
    }

    internal void AcceptDrops(FrameworkElement host, List<DockItem> list, Border? tile = null, DockItem? item = null)
    {
        host.AllowDrop = true;
        void Handle(DragEventArgs e, bool drop)
        {
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            if ((e.AllowedEffects & DragDropEffects.Copy) == 0 ||
                (_dragged == null && _catalogDrag == null && !e.Data.GetDataPresent(DataFormats.FileDrop))) return;
            int index = list.Count;
            DockItem? merge = null;
            if (tile != null && item != null)
            {
                double x = e.GetPosition(tile).X / Math.Max(1, tile.ActualWidth);
                bool center = x > .25 && x < .75 && item != _dragged;
                if (_hint != tile || center != _center)
                {
                    ClearHint();
                    _hint = tile;
                    _center = center;
                    _hover = DateTime.UtcNow;
                }
                if (center && (item.IsGroup || (DateTime.UtcNow - _hover).TotalMilliseconds >= 380))
                    merge = item;
                index = list.IndexOf(item) + (x < .5 ? 0 : 1);
                tile.BorderBrush = Brushes.DeepSkyBlue;
                tile.BorderThickness = merge != null ? new Thickness(2) :
                    new Thickness(x < .5 ? 3 : 0, 0, x < .5 ? 0 : 3, 0);
                tile.Background = merge != null ? Brushes.LightSkyBlue : DockPanel.HitSurface;
            }
            else ClearHint();
            e.Effects = DragDropEffects.Copy;
            if (!drop) return;
            ClearHint();
            if (_catalogDrag != null)
                PinFromCatalog(_catalogDrag, list, index, merge);
            else if (_dragged != null && _source != null)
            {
                if (_dragged == item) return;
                if (merge != null && merge.IsFolder && TryArchive(_dragged, merge)) return;
                if (_source == _overflowRunning) Import(new[] { _dragged.Path }, list, index, merge);
                else Edit(() => DockTree.Move(_source, _dragged, list, index, merge, T("group.default")));
            }
            else if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) Import(paths, list, index, merge);
        }
        host.DragEnter += (_, e) => Handle(e, false);
        host.DragOver += (_, e) => Handle(e, false);
        host.DragLeave += (_, _) => { if (_hint == tile) ClearHint(); };
        host.Drop += (_, e) => Handle(e, true);
    }

    private void BindDrag(Border tile, DockItem item, List<DockItem> list, Action click) =>
        BindPress(tile, click, () => BeginDrag(tile, item, list));

    // 在固定的入口坐标系里判断位移。鼠标捕获丢失、拖动或取消后，松手都不能再启动应用。
    private static void BindPress(Border tile, Action click, Action? drag = null)
    {
        Point? origin = null;
        tile.MouseLeftButtonDown += (_, e) => {
            origin = tile.CaptureMouse() ? e.GetPosition(tile) : null;
            e.Handled = true;
        };
        tile.LostMouseCapture += (_, _) => origin = null;
        tile.MouseMove += (_, e) => {
            if (!origin.HasValue || e.LeftButton != MouseButtonState.Pressed ||
                (e.GetPosition(tile) - origin.Value).Length < 6) return;
            origin = null;
            tile.ReleaseMouseCapture();
            drag?.Invoke();
        };
        tile.MouseLeftButtonUp += (_, e) => {
            if (!origin.HasValue) return;
            origin = null;
            tile.ReleaseMouseCapture();
            e.Handled = true;
            click();
        };
    }

    internal Border Tile(DockItem item, List<DockItem> list)
    {
        var tile = ButtonTile(Artwork(item), item.Name);
        tile.Tag = item;
        BindWindows(tile, item);
        tile.Opacity = item.IsMissing ? .45 : 1;
        BindDrag(tile, item, list, () => {
            if (item.IsGroup) ShowFolder(item);
            else { _folder?.Dismiss(); OpenApp(item, tile); }
        });
        tile.MouseRightButtonUp += (_, e) => {
            e.Handled = true;
            var menu = new ContextMenu();
            if (item.IsGroup)
                Option(menu, L("重命名", "Rename"), () => {
                    if (_folder?.Group != item || _folder.IsClosing) ShowFolder(item);
                    _folder?.BeginRename();
                });
            else
            {
                Option(menu, L("打开新实例", "Launch new instance"), () => OpenApp(item, tile, true));
                Option(menu, L("发送到桌面", "Send to desktop"), () => Export(item));
                string path = ShortcutExport.Resolve(item.Path);
                if (Path.IsPathRooted(path) && Path.GetDirectoryName(path) is string parent)
                    Option(menu, L("打开所在文件夹", "Open location"), () => ItemLauncher.Open(new DockItem { Path = parent, Name = parent }));
                if (DesktopDeleteGuard.CanDelete(item.Path))
                {
                    var deleteEntry = Option(menu, L("移到回收站", "Move to Recycle Bin"), () => DeleteToRecycleBin(item));
                    StyleDeleteMenuItem(deleteEntry);
                }
            }
            if (item.IsGroup)
            {
                Option(menu, L("添加应用", "Add apps"), () => AddFiles(this, item.Children!));
                Option(menu, L("解散文件夹", "Dissolve folder"), () => Dissolve(list, item));
            }
            if (list != _items)
                Option(menu, L("移出到 Dock", "Move to Dock"), () => Edit(() => DockTree.Move(list, item, _items, _items.Count, null, "")));
            var unpinEntry = Option(menu, L("取消固定", "Unpin"), () => Unpin(list, item));
            StyleUnpinMenuItem(unpinEntry);
            AddCloseWindowOption(menu, item, tile);
            ShowMenu(menu, tile);
        };
        AcceptDrops(tile, list, tile, item);
        return tile;
    }

    private static void StyleDeleteMenuItem(MenuItem entry)
    {
        var brush = new SolidColorBrush(Color.FromRgb(190, 38, 38));
        brush.Freeze();
        entry.Foreground = brush;
        entry.Icon = new TextBlock {
            Text = "\uE74D",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 13,
            Foreground = brush,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private static void StyleUnpinMenuItem(MenuItem entry)
    {
        var brush = new SolidColorBrush(Color.FromRgb(128, 128, 128));
        brush.Freeze();
        entry.Icon = new TextBlock {
            Text = "\uE77A",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 13,
            Foreground = brush,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }
}
