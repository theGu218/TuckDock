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
        if (restoreSnapshot) RenderDock();
        else SyncDockAnimated(refreshGroups: true);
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

    private void Import(string[] paths, List<DockItem> dest, int index, DockItem? target) =>
        ImportCore(paths, dest, index, target, null);

    private void ImportCore(string[] paths, List<DockItem> dest, int index, DockItem? target, Border? anchor)
    {
        var unique = paths.Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathRooted(p))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var fresh = new List<string>();
        var existing = new List<DockItem>();
        foreach (string p in unique)
        {
            if (FindPin(p) is { } pin)
            {
                if (!existing.Contains(pin)) existing.Add(pin);
            }
            else fresh.Add(p);
        }

        Border tipAnchor = anchor ?? _frame;
        if (fresh.Count == 0)
        {
            if (existing.Count == 0)
            {
                ShowFeedback(L(
                    "无法拖入：仅支持本地文件、文件夹或快捷方式",
                    "Cannot pin: only local files, folders, or shortcuts are supported"), tipAnchor, 2800);
                return;
            }
            HandleExistingImport(existing, dest, index, target, tipAnchor);
            return;
        }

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
            foreach (string file in fresh)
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
        if (existing.Count > 0)
        {
            ShowFeedback(L(
                $"已添加 {fresh.Count} 项，另有 {existing.Count} 项已固定在 Dock 中已跳过",
                $"Pinned {fresh.Count} item(s); skipped {existing.Count} already pinned"), tipAnchor, 2600);
        }
    }

    /// <summary>
    /// 处理拖入已固定项目：若原条目位于其他文件夹或拖到新目标分组，则智能移位到放手处并提示；
    /// 若已在当前位置，则不重复添加，并用清晰气泡说明所在位置，替代无提示的报错音。
    /// </summary>
    private void HandleExistingImport(List<DockItem> existing, List<DockItem> dest, int index, DockItem? target, Border tipAnchor)
    {
        int moved = 0;
        string? movedName = null, fromFolder = null, toFolder = target?.IsGroup == true ? target.Name : FolderNameForList(dest);
        var movedList = new List<(DockItem Pin, List<DockItem> Parent, string? OldFolder)>();
        foreach (var pin in existing)
        {
            var (parent, oldFolder) = LocatePin(pin);
            if (parent == null) continue;
            bool shouldMove = parent != dest || (target != null && target != pin);
            if (shouldMove) movedList.Add((pin, parent, oldFolder));
        }

        if (movedList.Count > 0)
        {
            Edit(() => {
                DockItem? mergeTarget = target;
                int insertAt = index;
                foreach (var (pin, parent, oldFolder) in movedList)
                {
                    if (!DockTree.Move(parent, pin, dest, insertAt, mergeTarget, T("group.default"))) continue;
                    moved++;
                    movedName ??= pin.Name;
                    fromFolder ??= oldFolder;
                    if (mergeTarget != null && !mergeTarget.IsGroup)
                    {
                        // 首次与单个图标合并后生成了新分组，后续条目归入同一新分组。
                        int groupIdx = dest.FindIndex(i => i.IsGroup && i.Children != null && i.Children.Contains(pin));
                        if (groupIdx >= 0) mergeTarget = dest[groupIdx];
                    }
                    else if (mergeTarget == null) insertAt = Math.Min(dest.Count, insertAt + 1);
                }
            });
            if (moved > 0)
            {
                string destLabel = toFolder != null ? L($"「{toFolder}」", $"\"{toFolder}\"") : L("主栏", "Dock");
                string msg = moved == 1 && movedName != null
                    ? (fromFolder != null
                        ? L($"已将「{movedName}」从「{fromFolder}」移到{destLabel}", $"Moved \"{movedName}\" from \"{fromFolder}\" to {destLabel}")
                        : L($"已将「{movedName}」移到{destLabel}", $"Moved \"{movedName}\" to {destLabel}"))
                    : L($"已将 {moved} 个已固定项移到{destLabel}", $"Moved {moved} pinned item(s) to {destLabel}");
                ShowFeedback(msg, tipAnchor, 2600);
                return;
            }
        }

        // 已在目标位置：清晰告知用户所在位置，避免“有蓝线但一声报错进不去”的困惑。
        var first = existing[0];
        var (_, locFolder) = LocatePin(first);
        string reason = existing.Count == 1
            ? (locFolder != null
                ? L($"「{first.Name}」已在「{locFolder}」文件夹中，无需重复添加", $"\"{first.Name}\" is already in folder \"{locFolder}\"")
                : L($"「{first.Name}」已固定在主栏中，无需重复添加", $"\"{first.Name}\" is already pinned to the Dock"))
            : L($"这 {existing.Count} 项都已固定在 Dock 中，无需重复添加", $"All {existing.Count} item(s) are already pinned to the Dock");
        ShowFeedback(reason, tipAnchor, 2800);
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
            bool externalFile = _dragged == null && _catalogDrag == null && e.Data.GetDataPresent(DataFormats.FileDrop);
            DragDropEffects effect = (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy
                : externalFile && (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link
                : externalFile && (e.AllowedEffects & DragDropEffects.Move) != 0 ? DragDropEffects.Move
                : DragDropEffects.None;
            if (effect == DragDropEffects.None || (_dragged == null && _catalogDrag == null && !externalFile)) return;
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
            e.Effects = effect;
            if (!drop) return;
            ClearHint();
            if (_catalogDrag != null)
                PinFromCatalog(_catalogDrag, list, index, merge);
            else if (_dragged != null && _source != null)
            {
                if (_dragged == item) return;
                if (merge != null && merge.IsFolder && TryArchive(_dragged, merge)) return;
                if (_source == _overflowRunning) ImportCore(new[] { _dragged.Path }, list, index, merge, tile);
                else Edit(() => DockTree.Move(_source, _dragged, list, index, merge, T("group.default")));
            }
            else if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) ImportCore(paths, list, index, merge, tile);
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
