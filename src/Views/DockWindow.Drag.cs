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
    private LiveDragState? _liveDrag;
    private Border? _hint;
    private DateTime _hover;
    internal bool Editing => _dragged != null || _liveDrag != null || _catalogDrag != null || _menu;
    private bool _center;
    private readonly List<(string From, string To)> _moves = new();

    private static readonly SolidColorBrush LiveMergeFill = FreezeDragBrush(Color.FromArgb(0x55, 0x87, 0xCE, 0xFA));
    private static SolidColorBrush FreezeDragBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private sealed class LiveDragState
    {
        internal readonly Border Tile;
        internal readonly DockItem Item;
        internal readonly bool IsRunning;
        internal readonly double GrabOffsetX;
        internal readonly double BaseSize;
        internal readonly double Pitch;
        internal readonly int StartPanelIndex;
        internal readonly int ZoneStart;
        internal readonly int ZoneCount;
        internal readonly double TargetOpacity;
        internal readonly TranslateTransform Move = new();
        internal readonly ScaleTransform Scale = new(1.08, 1.08);
        internal readonly DispatcherTimer DwellTimer = new() { Interval = TimeSpan.FromMilliseconds(75) };
        internal int CurrentPanelIndex;
        internal Border? MergeTile;
        internal DockItem? MergeTarget;
        internal DateTime MergeSince;
        internal double MergeAnchorX;
        internal int? PinInsertIndex;
        internal Border? PinHintTile;
        internal bool HandedOff;

        internal LiveDragState(Border tile, DockItem item, bool isRunning, double grabOffsetX,
            double baseSize, double pitch, int startPanelIndex, int zoneStart, int zoneCount, double targetOpacity)
        {
            Tile = tile;
            Item = item;
            IsRunning = isRunning;
            GrabOffsetX = grabOffsetX;
            BaseSize = baseSize;
            Pitch = pitch;
            StartPanelIndex = CurrentPanelIndex = startPanelIndex;
            ZoneStart = zoneStart;
            ZoneCount = zoneCount;
            TargetOpacity = targetOpacity;
            Move.Y = -5;
        }
    }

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
            else if (list == _items && _panel.Children.Count > _panel.AfterTools)
            {
                // 落点位于主栏固定区图标间的 8px 缝隙内时，按横坐标匹配最近插入位，避免被甩到末尾；
                // 落在固定区外侧（如底板空白边缘或工具区）时保持默认追加至末尾。
                var pins = VisiblePinnedTiles();
                if (pins.Count > 0)
                {
                    double pitch = _panel.BaseSize + _panel.Spacing;
                    double px = e.GetPosition(_panel).X;
                    double firstLeft = pins[0].PanelIndex * pitch;
                    double lastRight = pins[pins.Count - 1].PanelIndex * pitch + _panel.BaseSize;
                    if (px >= firstLeft && px <= lastRight)
                    {
                        var bounds = pins.Select(p => (p.PanelIndex * pitch, _panel.BaseSize)).ToList();
                        int visInsert = DockDragMath.NearestInsertIndex(px, bounds);
                        index = MapVisiblePinInsertToItemsIndex(pins, visInsert);
                        Border cueTile = visInsert < pins.Count ? pins[visInsert].Tile : pins[pins.Count - 1].Tile;
                        bool onLeft = visInsert < pins.Count;
                        if (_hint != cueTile) ClearHint();
                        _hint = cueTile;
                        cueTile.BorderBrush = Brushes.DeepSkyBlue;
                        cueTile.BorderThickness = new Thickness(onLeft ? 3 : 0, 0, onLeft ? 0 : 3, 0);
                        cueTile.Background = DockPanel.HitSurface;
                    }
                    else ClearHint();
                }
                else ClearHint();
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

    private List<(Border Tile, DockItem Item, int PanelIndex)> VisiblePinnedTiles()
    {
        var result = new List<(Border, DockItem, int)>();
        int start = Math.Max(0, _panel.AfterTools);
        for (int i = start; i < _panel.Children.Count; i++)
        {
            if (_panel.Children[i] is not Border t || DockPanel.GetIsExiting(t)) continue;
            if (t.Tag is DockItem item && item != _more) result.Add((t, item, i));
            else if (t.Tag is string || t.Tag == _more) break;
        }
        return result;
    }

    private int MapVisiblePinInsertToItemsIndex(List<(Border Tile, DockItem Item, int PanelIndex)> pins, int visInsert)
    {
        if (pins.Count == 0) return _items.Count;
        if (visInsert <= 0)
        {
            int idx = _items.IndexOf(pins[0].Item);
            return idx >= 0 ? idx : 0;
        }
        if (visInsert >= pins.Count)
        {
            int idx = _items.IndexOf(pins[pins.Count - 1].Item);
            return idx >= 0 ? idx + 1 : _items.Count;
        }
        int nextIdx = _items.IndexOf(pins[visInsert].Item);
        return nextIdx >= 0 ? nextIdx : _items.Count;
    }

    private void BindDrag(Border tile, DockItem item, List<DockItem> list, Action click) =>
        BindPress(tile, click, _ => BeginDrag(tile, item, list));

    private void BindLiveDrag(Border tile, DockItem item, bool isRunning, Action click) =>
        BindPress(tile, click, grabOffsetX => BeginLiveDrag(tile, item, isRunning, grabOffsetX));

    // 在固定的入口坐标系里判断位移。鼠标捕获丢失、拖动或取消后，松手都不能再启动应用。
    private static void BindPress(Border tile, Action click, Action<double>? drag = null)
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
            double grabX = origin.Value.X;
            origin = null;
            tile.ReleaseMouseCapture();
            drag?.Invoke(grabX);
        };
        tile.MouseLeftButtonUp += (_, e) => {
            if (!origin.HasValue) return;
            origin = null;
            tile.ReleaseMouseCapture();
            e.Handled = true;
            click();
        };
    }

    /// <summary>
    /// 主栏内图标实时左右跟手拖动：当前图标轻微浮起跟随鼠标，邻居实时平滑让位；
    /// 刻意停在邻居正中央 >=420ms 才触发合并/归档，垂直拉离主栏 >48px 无缝交接给外部导出拖拽。
    /// </summary>
    private void BeginLiveDrag(Border tile, DockItem item, bool isRunning, double grabOffsetX)
    {
        if (_liveDrag != null || _dragged != null) return;
        _transitions.FinishImmediately();
        ClosePreview();
        _folder?.Dismiss();
        _panel.ClearPointer();

        int idx = _panel.Children.IndexOf(tile);
        if (idx < 0) return;

        int zoneStart, zoneCount;
        if (!isRunning)
        {
            var pins = VisiblePinnedTiles();
            if (pins.Count == 0) return;
            zoneStart = pins[0].PanelIndex;
            zoneCount = pins.Count;
        }
        else
        {
            zoneStart = Math.Max(_panel.AfterTools, _panel.BeforeRunning);
            int count = 0;
            for (int i = zoneStart; i < _panel.Children.Count; i++)
            {
                if (_panel.Children[i] is Border t && !DockPanel.GetIsExiting(t) && t.Tag is string) count++;
                else break;
            }
            if (count == 0) return;
            zoneCount = count;
        }

        double baseSize = Math.Max(24, _panel.BaseSize);
        double pitch = baseSize + _panel.Spacing;
        double clampedGrab = Math.Max(0, Math.Min(baseSize, grabOffsetX));
        double targetOp = !isRunning && item.IsMissing ? 0.45 : 1.0;

        var state = new LiveDragState(tile, item, isRunning, clampedGrab, baseSize, pitch, idx, zoneStart, zoneCount, targetOp);
        _liveDrag = state;

        tile.RenderTransformOrigin = new Point(0.5, 0.5);
        tile.RenderTransform = new TransformGroup { Children = { state.Scale, state.Move } };
        Panel.SetZIndex(tile, 500);
        tile.Cursor = Cursors.SizeWE;

        _panel.MouseMove += OnLiveDragMove;
        _panel.MouseLeftButtonUp += OnLiveDragUp;
        _panel.LostMouseCapture += OnLiveDragLostCapture;
        state.DwellTimer.Tick += OnLiveDragDwellTick;
        state.DwellTimer.Start();

        if (!_preview && !_panel.CaptureMouse())
        {
            CancelLiveDrag();
            return;
        }
    }

    private void OnLiveDragMove(object sender, MouseEventArgs e)
    {
        if (_liveDrag == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { FinishLiveDrag(commit: true); return; }
        UpdateLiveDragAt(e.GetPosition(_panel));
    }

    private void OnLiveDragUp(object sender, MouseButtonEventArgs e)
    {
        if (_liveDrag == null) return;
        e.Handled = true;
        FinishLiveDrag(commit: true);
    }

    private void OnLiveDragLostCapture(object sender, MouseEventArgs e)
    {
        if (_liveDrag == null || _liveDrag.HandedOff) return;
        FinishLiveDrag(commit: true);
    }

    private void OnLiveDragDwellTick(object? sender, EventArgs e)
    {
        var s = _liveDrag;
        if (s == null || s.IsRunning || s.MergeTile == null || s.MergeTarget != null) return;
        if ((DateTime.UtcNow - s.MergeSince).TotalMilliseconds >= 420 && s.MergeTile.Tag is DockItem target && target != s.Item)
        {
            s.MergeTarget = target;
            s.MergeTile.BorderBrush = Brushes.DeepSkyBlue;
            s.MergeTile.BorderThickness = new Thickness(2);
            s.MergeTile.Background = LiveMergeFill;
        }
    }

    private void UpdateLiveDragAt(Point pos)
    {
        var s = _liveDrag;
        if (s == null) return;

        // 固定项向上/向下大幅拉出主栏：自动复位横向偏移并无缝交接给外部系统拖放（导出桌面/拖进外部）。
        if (!s.IsRunning && DockDragMath.ShouldHandoffExternal(pos.Y, 0, _panel.ActualHeight))
        {
            s.HandedOff = true;
            var tile = s.Tile;
            var item = s.Item;
            CancelLiveDrag();
            BeginDrag(tile, item, _items);
            return;
        }

        double pitch = s.Pitch;
        double minLeft = (!s.IsRunning ? s.ZoneStart : Math.Max(_panel.AfterTools, 0)) * pitch - pitch * 0.35;
        double maxLeft = (s.ZoneStart + s.ZoneCount - 1) * pitch + pitch * 0.35;
        double desiredLeft = Math.Max(minLeft, Math.Min(maxLeft, pos.X - s.GrabOffsetX));
        double draggedCenterX = desiredLeft + s.BaseSize * 0.5;
        s.Move.X = desiredLeft - s.CurrentPanelIndex * pitch;

        if (s.IsRunning)
        {
            UpdateRunningLiveDrag(s, desiredLeft, draggedCenterX);
            return;
        }

        int slotOffset = DockDragMath.ComputeSlotIndex(draggedCenterX, s.ZoneStart * pitch, pitch, s.ZoneCount);
        int targetPanelIdx = s.ZoneStart + slotOffset;
        if (targetPanelIdx == s.CurrentPanelIndex)
        {
            ClearLiveMergeCue(s);
            return;
        }

        var targetTile = _panel.Children[targetPanelIdx] as Border;
        double rel = (draggedCenterX - targetPanelIdx * pitch) / s.BaseSize;
        bool inCenter = Math.Abs(targetPanelIdx - s.CurrentPanelIndex) == 1
            && targetTile != null && targetTile.Tag is DockItem targetItem && targetItem != s.Item
            && rel >= 0.32 && rel <= 0.68;

        if (inCenter && targetTile != null)
        {
            if (s.MergeTile != targetTile)
            {
                ClearLiveMergeCue(s);
                s.MergeTile = targetTile;
                s.MergeSince = DateTime.UtcNow;
                s.MergeAnchorX = pos.X;
            }
            else if (Math.Abs(pos.X - s.MergeAnchorX) > 6)
            {
                if (s.MergeTarget != null) ClearLiveMergeCue(s);
                s.MergeTile = targetTile;
                s.MergeSince = DateTime.UtcNow;
                s.MergeAnchorX = pos.X;
            }
            return;
        }

        bool crossed = Math.Abs(targetPanelIdx - s.CurrentPanelIndex) > 1
            || (targetPanelIdx > s.CurrentPanelIndex && rel > 0.68)
            || (targetPanelIdx < s.CurrentPanelIndex && rel < 0.32);
        if (crossed)
        {
            ClearLiveMergeCue(s);
            SwapLiveTileSlot(s, targetPanelIdx, desiredLeft);
        }
    }

    private void UpdateRunningLiveDrag(LiveDragState s, double desiredLeft, double draggedCenterX)
    {
        double pitch = s.Pitch;
        var pins = VisiblePinnedTiles();
        bool overPinZone = pins.Count > 0 && draggedCenterX < s.ZoneStart * pitch - pitch * 0.2;
        if (overPinZone)
        {
            var bounds = pins.Select(p => (p.PanelIndex * pitch, s.BaseSize)).ToList();
            int visInsert = DockDragMath.NearestInsertIndex(draggedCenterX, bounds);
            int itemsInsert = MapVisiblePinInsertToItemsIndex(pins, visInsert);
            Border cueTile = visInsert < pins.Count ? pins[visInsert].Tile : pins[pins.Count - 1].Tile;
            bool onLeft = visInsert < pins.Count;
            if (s.PinHintTile != null && s.PinHintTile != cueTile)
            {
                s.PinHintTile.BorderThickness = new Thickness(0);
                s.PinHintTile.Background = DockPanel.HitSurface;
            }
            s.PinHintTile = cueTile;
            s.PinInsertIndex = itemsInsert;
            cueTile.BorderBrush = Brushes.DeepSkyBlue;
            cueTile.BorderThickness = new Thickness(onLeft ? 3 : 0, 0, onLeft ? 0 : 3, 0);
            return;
        }

        ClearLivePinCue(s);
        if (s.ZoneCount < 2) return;
        int slotOffset = DockDragMath.ComputeSlotIndex(draggedCenterX, s.ZoneStart * pitch, pitch, s.ZoneCount);
        int targetPanelIdx = s.ZoneStart + slotOffset;
        if (targetPanelIdx != s.CurrentPanelIndex)
            SwapLiveTileSlot(s, targetPanelIdx, desiredLeft);
    }

    private void SwapLiveTileSlot(LiveDragState s, int targetPanelIdx, double desiredLeft)
    {
        int oldIdx = s.CurrentPanelIndex;
        if (oldIdx == targetPanelIdx || targetPanelIdx < s.ZoneStart || targetPanelIdx >= s.ZoneStart + s.ZoneCount) return;

        // 记录将要位移的邻居及其旧槽位坐标
        int lo = Math.Min(oldIdx, targetPanelIdx);
        int hi = Math.Max(oldIdx, targetPanelIdx);
        var displaced = new List<(Border Tile, int OldIdx)>();
        for (int i = lo; i <= hi; i++)
        {
            if (i != oldIdx && _panel.Children[i] is Border n) displaced.Add((n, i));
        }

        _panel.Children.RemoveAt(oldIdx);
        _panel.Children.Insert(targetPanelIdx, s.Tile);
        s.CurrentPanelIndex = targetPanelIdx;
        // 立刻按新槽位重算位移偏移，保持被拖图标视觉紧贴鼠标零跳动
        s.Move.X = desiredLeft - targetPanelIdx * s.Pitch;

        bool animate = AnimateTiles;
        foreach (var (neighbor, prevIdx) in displaced)
        {
            int newIdx = _panel.Children.IndexOf(neighbor);
            if (newIdx < 0 || newIdx == prevIdx) continue;
            double dx = (prevIdx - newIdx) * s.Pitch;
            if (animate) _transitions.TrackSlide(neighbor, dx, neighbor.Opacity, Settings.Speed);
        }
    }

    private static void ClearLiveMergeCue(LiveDragState s)
    {
        if (s.MergeTile != null)
        {
            s.MergeTile.BorderThickness = new Thickness(0);
            s.MergeTile.Background = DockPanel.HitSurface;
            s.MergeTile = null;
        }
        s.MergeTarget = null;
    }

    private static void ClearLivePinCue(LiveDragState s)
    {
        if (s.PinHintTile != null)
        {
            s.PinHintTile.BorderThickness = new Thickness(0);
            s.PinHintTile.Background = DockPanel.HitSurface;
            s.PinHintTile = null;
        }
        s.PinInsertIndex = null;
    }

    internal void CancelLiveDrag() => FinishLiveDrag(commit: false);

    private void FinishLiveDrag(bool commit)
    {
        var s = _liveDrag;
        if (s == null) return;
        _liveDrag = null;

        s.DwellTimer.Stop();
        s.DwellTimer.Tick -= OnLiveDragDwellTick;
        _panel.MouseMove -= OnLiveDragMove;
        _panel.MouseLeftButtonUp -= OnLiveDragUp;
        _panel.LostMouseCapture -= OnLiveDragLostCapture;
        if (_panel.IsMouseCaptured) _panel.ReleaseMouseCapture();

        var mergeTarget = commit ? s.MergeTarget : null;
        int? pinInsert = commit ? s.PinInsertIndex : null;
        ClearLiveMergeCue(s);
        ClearLivePinCue(s);

        double residualDx = s.Move.X;
        Panel.SetZIndex(s.Tile, 0);
        s.Tile.Cursor = Cursors.Hand;
        s.Tile.RenderTransform = Transform.Identity;

        if (!commit)
        {
            if (s.CurrentPanelIndex != s.StartPanelIndex && _panel.Children.Contains(s.Tile))
            {
                _panel.Children.Remove(s.Tile);
                _panel.Children.Insert(Math.Min(s.StartPanelIndex, _panel.Children.Count), s.Tile);
            }
            _panel.BindHover(Settings);
            _panel.InvalidateArrange();
            return;
        }

        if (s.IsRunning)
        {
            if (pinInsert.HasValue)
            {
                ImportCore(new[] { s.Item.Path }, _items, pinInsert.Value, null, s.Tile);
                return;
            }
            if (s.CurrentPanelIndex != s.StartPanelIndex)
                CommitVisibleRunningOrder(s);
            if (AnimateTiles && Math.Abs(residualDx) > 1.0)
                _transitions.TrackSlide(s.Tile, residualDx, 1.0, Settings.Speed);
            _panel.BindHover(Settings);
            return;
        }

        // 固定区：合并进文件夹 / 归档进真实目录
        if (mergeTarget != null)
        {
            if (s.CurrentPanelIndex != s.StartPanelIndex && _panel.Children.Contains(s.Tile))
            {
                _panel.Children.Remove(s.Tile);
                _panel.Children.Insert(Math.Min(s.StartPanelIndex, _panel.Children.Count), s.Tile);
            }
            if (mergeTarget.IsFolder)
            {
                _source = _items;
                try { if (TryArchive(s.Item, mergeTarget)) return; }
                finally { _source = null; }
            }
            Edit(() => DockTree.Move(_items, s.Item, _items, _items.IndexOf(mergeTarget), mergeTarget, T("group.default")));
            return;
        }

        // 固定区：横向重排落位并持久化（保留撤销栈与局部无闪烁平滑归位）
        if (s.CurrentPanelIndex != s.StartPanelIndex)
        {
            var visiblePins = VisiblePinnedTiles();
            int visIdx = visiblePins.FindIndex(p => p.Item == s.Item);
            if (visIdx >= 0)
            {
                DockItem? prevPin = visIdx > 0 ? visiblePins[visIdx - 1].Item : null;
                DockItem? nextPin = visIdx + 1 < visiblePins.Count ? visiblePins[visIdx + 1].Item : null;
                Edit(() => {
                    int oldItemIdx = _items.IndexOf(s.Item);
                    if (oldItemIdx < 0) return;
                    _items.RemoveAt(oldItemIdx);
                    int insertAt;
                    if (prevPin != null && _items.IndexOf(prevPin) is int pi && pi >= 0) insertAt = pi + 1;
                    else if (nextPin != null && _items.IndexOf(nextPin) is int ni && ni >= 0) insertAt = ni;
                    else insertAt = _items.Count;
                    _items.Insert(Math.Max(0, Math.Min(_items.Count, insertAt)), s.Item);
                }, undoable: true, refreshFolder: false);
                _folder?.Refresh();
            }
        }

        if (AnimateTiles && Math.Abs(residualDx) > 1.0)
            _transitions.TrackSlide(s.Tile, residualDx, s.TargetOpacity, Settings.Speed);
        _panel.BindHover(Settings);
    }

    private void CommitVisibleRunningOrder(LiveDragState s)
    {
        var visiblePaths = new List<string>();
        for (int i = s.ZoneStart; i < _panel.Children.Count; i++)
        {
            if (_panel.Children[i] is Border t && !DockPanel.GetIsExiting(t) && t.Tag is string p) visiblePaths.Add(p);
            else break;
        }
        int visIdx = visiblePaths.FindIndex(p => string.Equals(p, s.Item.Path, StringComparison.OrdinalIgnoreCase));
        if (visIdx < 0) return;
        string? prevPath = visIdx > 0 ? visiblePaths[visIdx - 1] : null;
        string? nextPath = visIdx + 1 < visiblePaths.Count ? visiblePaths[visIdx + 1] : null;
        int oldIdx = _runningOrder.FindIndex(p => string.Equals(p, s.Item.Path, StringComparison.OrdinalIgnoreCase));
        if (oldIdx < 0) return;
        string moved = _runningOrder[oldIdx];
        _runningOrder.RemoveAt(oldIdx);
        int insertAt;
        if (prevPath != null && _runningOrder.FindIndex(p => string.Equals(p, prevPath, StringComparison.OrdinalIgnoreCase)) is int pi && pi >= 0)
            insertAt = pi + 1;
        else if (nextPath != null && _runningOrder.FindIndex(p => string.Equals(p, nextPath, StringComparison.OrdinalIgnoreCase)) is int ni && ni >= 0)
            insertAt = ni;
        else
            insertAt = _runningOrder.Count;
        _runningOrder.Insert(Math.Max(0, Math.Min(_runningOrder.Count, insertAt)), moved);
    }

    internal Border Tile(DockItem item, List<DockItem> list)
    {
        var tile = ButtonTile(Artwork(item), item.Name);
        tile.Tag = item;
        BindWindows(tile, item);
        tile.Opacity = item.IsMissing ? .45 : 1;
        void Click()
        {
            if (item.IsGroup) ShowFolder(item);
            else { _folder?.Dismiss(); OpenApp(item, tile); }
        }
        if (list == _items)
            BindPress(tile, Click, grabOffsetX => {
                if (tile.Parent == _panel) BeginLiveDrag(tile, item, isRunning: false, grabOffsetX);
                else BeginDrag(tile, item, list);
            });
        else BindDrag(tile, item, list, Click);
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
