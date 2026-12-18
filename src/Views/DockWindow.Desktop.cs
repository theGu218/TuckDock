using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using TuckDock.Models;
using TuckDock.Services;
using static TuckDock.Services.Strings;

namespace TuckDock.Views;

/// <summary>
/// 桌面自动收录：监视用户桌面，把新增/创建的文件、文件夹、快捷方式
/// 自动加入应用中心（独立清单）并在主栏的指定文件夹里显示；
/// 桌面上删除的条目也会自动移除。
/// </summary>
public partial class DockWindow
{
    private FileSystemWatcher? _desktopWatcher;
    private DispatcherTimer? _desktopTimer;
    private HashSet<string> _desktopSeen = new(StringComparer.OrdinalIgnoreCase);
    private bool _desktopSeenLoaded;
    private readonly CollectedShortcutMap _collectedShortcuts;
    private readonly Dictionary<string, DateTime> _delayedRemovedShortcuts = new(StringComparer.OrdinalIgnoreCase);
    private DispatcherTimer? _desktopRetryTimer;
    private const int DelayedRemovalMs = 500;
    private const string DefaultWatchFolder = "桌面新增";
    private const string SeenFileName = "desktop-watch-seen.txt";

    private static string DesktopRoot => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    private string DesktopSeenPath => Path.Combine(_config.DataDirectory, SeenFileName);

    private void LoadDesktopSeen()
    {
        _desktopSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(DesktopSeenPath)) return;
            foreach (string raw in File.ReadAllLines(DesktopSeenPath, System.Text.Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length > 0) _desktopSeen.Add(line);
            }
        }
        catch (Exception ex) { LogService.Warn("读取桌面收录记录失败：" + ex.Message); }
    }

    private void SaveDesktopSeen()
    {
        try
        {
            Directory.CreateDirectory(_config.DataDirectory);
            File.WriteAllLines(DesktopSeenPath,
                _desktopSeen.OrderBy(p => p, StringComparer.OrdinalIgnoreCase), System.Text.Encoding.UTF8);
        }
        catch (Exception ex) { LogService.Warn("保存桌面收录记录失败：" + ex.Message); }
    }

    private void EnsureDesktopSeenLoaded()
    {
        if (_desktopSeenLoaded) return;
        LoadDesktopSeen();
        _desktopSeenLoaded = true;
    }

    /// <summary>
    /// 应用自己把文件放回桌面（取消固定还原、发送到桌面）后立即记入快照，
    /// 让 WatchDesktop 不再把它当成“新增桌面文件”重复收录。
    /// </summary>
    private void MarkDesktopPathsSeen(IEnumerable<string> paths)
    {
        EnsureDesktopSeenLoaded();
        bool changed = false;
        foreach (string raw in paths)
        {
            string? path = DesktopDeleteGuard.NormalizePath(raw);
            if (path != null && _desktopSeen.Add(path)) changed = true;
        }
        if (changed) SaveDesktopSeen();
    }

    /// <summary>Collect 把快捷方式移出桌面后同步快照，避免 WatchDesktop 把它当成用户删除。</summary>
    private void RemoveDesktopPathsSeen(IEnumerable<string> paths)
    {
        EnsureDesktopSeenLoaded();
        bool changed = false;
        foreach (string raw in paths)
        {
            string? path = DesktopDeleteGuard.NormalizePath(raw);
            if (path != null && _desktopSeen.Remove(path)) changed = true;
        }
        if (changed) SaveDesktopSeen();
    }

    private void RememberCollectedShortcut(string desktopPath, string storedPath)
    {
        if (_collectedShortcuts.Record(desktopPath, storedPath)) _collectedShortcuts.Save();
        RemoveDesktopPathsSeen(new[] { desktopPath });
    }

    private void ForgetCollectedShortcut(string storedPath)
    {
        if (_collectedShortcuts.ForgetByStored(storedPath)) _collectedShortcuts.Save();
    }

    /// <summary>
    /// Collect 开启时，.lnk 刚消失可能正处在“桌面 → 收纳目录”的移动过程中。
    /// 先保留一轮，500ms 后再确认；期间恢复、映射命中或已进入收纳目录都不会触发 Trim。
    /// </summary>
    private void ScheduleDelayedRemovalCheck()
    {
        if (_preview || Settings == null || !Settings.WatchDesktop || _delayedRemovedShortcuts.Count == 0)
        {
            _desktopRetryTimer?.Stop();
            return;
        }
        DateTime now = DateTime.UtcNow;
        DateTime next = _delayedRemovedShortcuts.Values.Min();
        TimeSpan wait = next - now;
        if (wait < TimeSpan.FromMilliseconds(25)) wait = TimeSpan.FromMilliseconds(25);
        if (_desktopRetryTimer == null)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = wait };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (!_preview && Settings.WatchDesktop) SyncDesktop();
            };
            _desktopRetryTimer = timer;
        }
        _desktopRetryTimer.Stop();
        _desktopRetryTimer.Interval = wait;
        _desktopRetryTimer.Start();
    }

    private static string ResolveWatchFolder(AppSettings settings) =>
        string.IsNullOrWhiteSpace(settings.WatchFolder) ? DefaultWatchFolder : settings.WatchFolder.Trim();

    private bool SkipDesktopEntry(FileSystemInfo entry)
    {
        if (entry.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return true;
        if (entry.Name.StartsWith("~$", StringComparison.Ordinal)) return true; // Office 临时文件
        if ((entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return true;
        return false;
    }

    private IEnumerable<string> DesktopEntries()
    {
        string root = DesktopRoot;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) yield break;
        FileSystemInfo[] entries;
        try { entries = new DirectoryInfo(root).GetFileSystemInfos(); }
        catch (Exception ex) { LogService.Warn("读取桌面目录失败：" + ex.Message); yield break; }
        foreach (var entry in entries)
        {
            if (SkipDesktopEntry(entry)) continue;
            yield return entry.FullName;
        }
    }

    /// <summary>按当前设置启动/停止桌面监视，并在开启时立即做一次全量同步。</summary>
    internal void ApplyDesktopWatch()
    {
        if (_preview || Settings == null) return;
        if (!Settings.WatchDesktop)
        {
            StopDesktopWatch();
            return;
        }
        if (_desktopWatcher == null)
        {
            string root = DesktopRoot;
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
            try
            {
                var watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                };
                watcher.Created += OnDesktopChanged;
                watcher.Deleted += OnDesktopChanged;
                watcher.Renamed += (_, _) => OnDesktopChanged(null, null!);
                watcher.Error += (_, e) => LogService.Warn("桌面监视出错：" + e.GetException().Message);
                watcher.EnableRaisingEvents = true;
                _desktopWatcher = watcher;
                LogService.Info("桌面自动收录已开启，监视 " + root);
            }
            catch (Exception ex)
            {
                LogService.Error("无法启动桌面监视", ex);
                _desktopWatcher = null;
                return;
            }
        }
        // 首次开启时用持久化的“已收录”快照，只收录之后新增的桌面条目
        EnsureDesktopSeenLoaded();
        SyncDesktop();
    }

    internal void StopDesktopWatch()
    {
        _desktopTimer?.Stop();
        _desktopRetryTimer?.Stop();
        _desktopRetryTimer = null;
        _delayedRemovedShortcuts.Clear();
        if (_desktopWatcher != null)
        {
            try
            {
                _desktopWatcher.EnableRaisingEvents = false;
                _desktopWatcher.Dispose();
            }
            catch (Exception ex) { LogService.Warn("停止桌面监视失败：" + ex.Message); }
            _desktopWatcher = null;
            LogService.Info("桌面自动收录已关闭");
        }
    }

    private void OnDesktopChanged(object? sender, FileSystemEventArgs e)
    {
        if (_preview) return;
        try
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_preview) return;
                _desktopTimer ??= CreateDesktopTimer();
                _desktopTimer.Stop();   // 合并短时间内的多次事件
                _desktopTimer.Start();
            }));
        }
        catch (Exception ex) { LogService.Warn("排队桌面变更失败：" + ex.Message); }
    }

    private DispatcherTimer CreateDesktopTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            SyncDesktop();
        };
        return timer;
    }

    /// <summary>比较桌面当前条目与上次快照，新增的收录，删除的移除。Collect 收纳的文件不算删除。</summary>
    internal void SyncDesktop()
    {
        if (_preview || Settings == null || !Settings.WatchDesktop) return;
        string root = DesktopRoot;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
        var current = new HashSet<string>(DesktopEntries(), StringComparer.OrdinalIgnoreCase);
        var added = current.Where(p => !_desktopSeen.Contains(p)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        var removed = _desktopSeen.Where(p => !current.Contains(p)).ToList();
        DateTime now = DateTime.UtcNow;

        // 延迟期间文件恢复，或已能对应到收纳目录文件：不再需要延迟检查。
        foreach (string pending in _delayedRemovedShortcuts.Keys.ToList())
        {
            if (current.Contains(pending)
                || _collectedShortcuts.FindStored(pending, _store.DirectoryPath) != null)
                _delayedRemovedShortcuts.Remove(pending);
        }

        var collected = new List<(string DesktopPath, string StoredPath)>();
        var trulyRemoved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var delayedKept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in removed)
        {
            string? storedPath = _collectedShortcuts.FindStored(path, _store.DirectoryPath);
            if (storedPath != null)
            {
                collected.Add((path, storedPath));
                _delayedRemovedShortcuts.Remove(path);
                continue;
            }
            if (Settings.Collect && ShortcutStore.IsShortcut(path))
            {
                if (_delayedRemovedShortcuts.TryGetValue(path, out DateTime due))
                {
                    if (now < due)
                    {
                        delayedKept.Add(path);
                        continue;
                    }
                    _delayedRemovedShortcuts.Remove(path);
                }
                else
                {
                    _delayedRemovedShortcuts[path] = now.AddMilliseconds(DelayedRemovalMs);
                    delayedKept.Add(path);
                    continue;
                }
            }
            _delayedRemovedShortcuts.Remove(path);
            trulyRemoved.Add(path);
        }
        // 延迟确认的快捷方式保留在快照里，下一轮仍会被当作“桌面缺失”重新判断。
        _desktopSeen = current;
        foreach (string path in delayedKept) _desktopSeen.Add(path);
        if (added.Count == 0 && removed.Count == 0)
        {
            ScheduleDelayedRemovalCheck();
            return;
        }
        SaveDesktopSeen();

        if (collected.Count > 0) _collectedShortcuts.Save();
        if (added.Count == 0 && collected.Count == 0 && trulyRemoved.Count == 0)
        {
            ScheduleDelayedRemovalCheck();
            return;
        }

        string folderName = ResolveWatchFolder(Settings);
        Edit(() =>
        {
            // 文件被 Collect 收走：把指向桌面旧路径的入口原地改到收纳路径，不能 Trim 掉。
            foreach (var (desktopPath, storedPath) in collected)
                RelocateDesktopReferences(desktopPath, storedPath);

            DockItem? folder = _items.FirstOrDefault(i => i.IsGroup && i.Name == folderName);
            if (trulyRemoved.Count > 0)
            {
                if (folder?.Children != null)
                    folder.Children.RemoveAll(i => !i.IsGroup && trulyRemoved.Contains(i.Path));
                // 只移除“文件已经不在”的条目，用户手动固定到别处的入口不动
                void Trim(List<DockItem> list)
                {
                    list.RemoveAll(i => !i.IsGroup && trulyRemoved.Contains(i.Path) && !File.Exists(i.Path) && !Directory.Exists(i.Path));
                    foreach (var g in list)
                        if (g.Children != null) Trim(g.Children);
                }
                Trim(_items);
                Trim(Catalog);
            }
            if (added.Count > 0)
            {
                var knownCatalog = new HashSet<string>(DockTree.Leaves(Catalog).Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
                var onDock = new HashSet<string>(DockTree.Leaves(_items).Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
                foreach (string path in added)
                {
                    bool dir = Directory.Exists(path);
                    string name = dir ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
                    if (string.IsNullOrWhiteSpace(name)) name = path;
                    var item = new DockItem { Name = name.Trim(), Path = path };
                    item.RefreshAvailability();
                    if (!onDock.Contains(path))
                    {
                        if (folder == null)
                        {
                            folder = new DockItem { Name = folderName, Children = new List<DockItem>() };
                            _items.Add(folder);
                        }
                        folder.Children!.Add(item);
                        onDock.Add(path);
                    }
                    if (!knownCatalog.Contains(path))
                    {
                        Catalog.Add(new DockItem { Name = item.Name, Path = path });
                        knownCatalog.Add(path);
                    }
                }
            }
        }, undoable: false);
        ScheduleDelayedRemovalCheck();
    }

    /// <summary>把主栏、应用清单和取消固定记录中指向桌面旧路径的条目改到收纳路径。</summary>
    private void RelocateDesktopReferences(string desktopPath, string storedPath)
    {
        void Relocate(List<DockItem> list)
        {
            foreach (DockItem item in DockTree.Leaves(list))
            {
                if (!item.IsGroup && string.Equals(item.Path, desktopPath, StringComparison.OrdinalIgnoreCase))
                {
                    item.Path = storedPath;
                    item.RefreshAvailability();
                }
            }
        }
        Relocate(_items);
        Relocate(Catalog);
        Relocate(_config.Recent);
    }

    /// <summary>设置里改了文件夹名：把已有自动文件夹改名，或合并到同名文件夹。</summary>
    internal void ChangeWatchFolder(string value)
    {
        string target = string.IsNullOrWhiteSpace(value) ? DefaultWatchFolder : value.Trim();
        string old = ResolveWatchFolder(Settings);
        if (old == target) return;
        Settings.WatchFolder = target;
        Edit(() =>
        {
            var from = _items.FirstOrDefault(i => i.IsGroup && i.Name == old);
            if (from == null) return;
            var to = _items.FirstOrDefault(i => i.IsGroup && i.Name == target);
            if (to == null) { from.Name = target; return; }
            foreach (var child in from.Children!.ToList())
            {
                if (child.IsGroup) continue;
                if (!to.Children!.Any(c => string.Equals(c.Path, child.Path, StringComparison.OrdinalIgnoreCase)))
                    to.Children!.Add(child);
            }
            _items.Remove(from);
        }, undoable: false);
    }
}
