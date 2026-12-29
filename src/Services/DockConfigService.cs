using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TuckDock.Models;

namespace TuckDock.Services;

/// <summary>
/// Dock 配置读写。
///
/// 存储位置：%APPDATA%\TuckDock\dock.txt，每行 <c>名称 TAB 路径</c>。
///
/// 数据安全约定：
/// <list type="bullet">
/// <item>加载时绝不丢弃路径暂不可用的条目，只标记 <see cref="DockItem.IsMissing"/>。</item>
/// <item>保存空列表是合法操作，下次启动仍然是空 Dock，不回落默认项。</item>
/// <item>写入是原子的：先写临时文件，再替换正式文件，并把旧内容留一份 .bak。</item>
/// </list>
/// </summary>
public class DockConfigService
{
    private const string FileName = "dock.txt";
    // 历史与布局共用一次原子替换。旧解析器会忽略没有制表符的历史行。
    private const string RecentPrefix = "[recent-v1] ";
    internal List<DockItem> Recent { get; } = new();
    private const string CatalogPrefix = "[apps-v1] ";
    internal List<DockItem> Catalog { get; } = new();
    private bool _hasCatalog;
    private bool _keepBackup;

    internal void IncludeNewPins(List<DockItem> before, List<DockItem> pins) =>
        AppCatalog.Include(Catalog, pins, before);

    private readonly string _dir;
    private readonly string _file;

    public DockConfigService() : this(null)
    {
    }

    public DockConfigService(string? baseDir)
    {
        _dir = ResolveDirectory(baseDir);
        _file = Path.Combine(_dir, FileName);
    }

    /// <summary>
    /// 优先使用 %APPDATA%\TuckDock；该位置不可写时（受限环境、便携使用）
    /// 回退到程序目录下的 data 子目录，保证配置一定能落盘。
    /// </summary>
    private static string ResolveDirectory(string? baseDir)
    {
        if (!string.IsNullOrEmpty(baseDir))
        {
            return baseDir!;
        }

        string preferred = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TuckDock");

        if (NativeMethods.IsDirectoryWritable(preferred, createDirectory: true))
        {
            return preferred;
        }

        string fallback = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        LogService.Warn("配置目录不可写，改用程序目录：" + fallback);
        return fallback;
    }

    /// <summary>配置文件完整路径。</summary>
    public string FilePath => _file;

    /// <summary>配置所在目录（图标状态标记等旁挂文件也放这里）。</summary>
    public string DataDirectory => _dir;

    /// <summary>备份文件路径（写入时自动生成）。</summary>
    public string BackupPath => _file + ".bak";

    /// <summary>配置是否存在（区分「首次运行」与「用户主动清空」）。</summary>
    public bool Exists => File.Exists(_file);

    /// <summary>
    /// 读取配置。文件不存在时返回默认项；文件存在但内容为空时返回空列表
    /// （表示用户删光了，不能自作主张塞回默认项）。
    /// </summary>
    public List<DockItem> Load()
    {
        Catalog.Clear();
        _hasCatalog = false;
        _keepBackup = false;
        var pins = LoadPins();
        if (!_hasCatalog)
        {
            AppCatalog.Include(Catalog, pins);
            AppCatalog.Include(Catalog, Recent);
            _hasCatalog = true;
        }
        return pins;
    }

    private List<DockItem> LoadPins()
    {
        Recent.Clear();
        if (!File.Exists(_file))
        {
            LogService.Info("配置文件不存在，使用默认项");
            return CreateDefaults();
        }

        try
        {
            string[] lines = File.ReadAllLines(_file, Encoding.UTF8);
            var items = ReadLayout(lines);

            // 文件里有内容却解析不出任何条目 —— 说明内容损坏。
            // 空主栏可以只有应用清单或历史记录。
            if (items.Count == 0 && (lines.Any(l => !IsRecent(l) && !IsCatalog(l)) ||
                lines.Length > 0 && Recent.Count == 0 && !_hasCatalog))
            {
                LogService.Error("配置文件内容无法解析，尝试从备份恢复");
                List<DockItem>? recovered = TryLoadBackup();
                return recovered ?? CreateDefaults();
            }

            foreach (DockItem item in items)
            {
                item.RefreshAvailability();
            }
            LogService.Info($"已加载 {items.Count} 个条目（{items.CountMissing()} 个暂不可用）");
            return items;
        }
        catch (Exception ex)
        {
            LogService.Error("读取配置失败，尝试备用文件", ex);
            return TryLoadBackup() ?? CreateDefaults();
        }
    }

    /// <summary>
    /// 保存配置（原子写入）。允许空列表。
    /// </summary>
    public void Save(IEnumerable<DockItem> items)
    {
        Directory.CreateDirectory(_dir);

        var lines = new List<string>();
        Serialize(items, 0, lines);
        foreach (var record in Recent.Take(DockTree.HistoryLimit))
        {
            var tree = new List<string>();
            Serialize(new[] { record }, 0, tree);
            lines.Add(RecentPrefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\n", tree))));
        }

        // 独立清单与固定布局同一次替换。显式空清单不能在重启时被旧记录填回。
        if (_hasCatalog)
        {
            var tree = new List<string>();
            Serialize(Catalog, 0, tree);
            lines.Add(CatalogPrefix + (tree.Count == 0 ? "-" :
                Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\n", tree)))));
        }
        string temp = _file + ".tmp";
        try
        {
            File.WriteAllLines(temp, lines, Encoding.UTF8);

            if (File.Exists(_file))
            {
                // File.Replace 在同一磁盘上是原子替换，并把旧文件保留为 .bak。
                File.Replace(temp, _file, _keepBackup ? null : BackupPath, ignoreMetadataErrors: true);
                _keepBackup = false;
            }
            else
            {
                File.Move(temp, _file);
            }
        }
        finally
        {
            // 替换或移动失败时，临时文件不能留在磁盘上。
            if (File.Exists(temp))
            {
                try
                {
                    File.Delete(temp);
                }
                catch
                {
                    // 删不掉也不影响下一次写入（会被覆盖）。
                }
            }
        }

        LogService.Info($"已保存 {lines.Count} 个条目");
    }

    private static bool IsRecent(string line) => line.StartsWith(RecentPrefix, StringComparison.Ordinal) && !line.Contains("\t");
    private static bool IsCatalog(string line) => line.StartsWith(CatalogPrefix, StringComparison.Ordinal) && !line.Contains("\t");

    private bool TryCatalog(string? row)
    {
        if (row == null) return false;
        var data = row.Substring(CatalogPrefix.Length);
        if (data == "-") return true;
        try
        {
            var text = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(data));
            var entries = ParseFile(text.Split('\n'));
            var check = new List<string>();
            Serialize(entries, 0, check);
            if (entries.Count == 0 || text != string.Join("\n", check)) return false;
            Catalog.AddRange(entries);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or DecoderFallbackException) { return false; }
    }

    private List<DockItem> ReadLayout(string[] lines)
    {
        Recent.Clear();
        Catalog.Clear();
        var rowApps = lines.FirstOrDefault(IsCatalog);
        _hasCatalog = TryCatalog(rowApps);
        if (rowApps != null && !_hasCatalog)
        {
            // 清单单独受损时保留最新主栏，避免用损坏的主文件覆盖最后一份有效备份。
            _keepBackup = true;
            try
            {
                if (File.Exists(BackupPath))
                    _hasCatalog = TryCatalog(File.ReadLines(BackupPath, Encoding.UTF8).FirstOrDefault(IsCatalog));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { LogService.Warn("无法读取清单备份：" + ex.Message); }
            LogService.Warn(_hasCatalog ? "已从备份恢复应用清单" : "应用清单损坏，从固定项与最近记录重建");
        }
        foreach (var row in lines.Where(IsRecent))
        {
            if (Recent.Count == DockTree.HistoryLimit) break;
            try
            {
                string text = Encoding.UTF8.GetString(Convert.FromBase64String(row.Substring(RecentPrefix.Length)));
                var record = ParseFile(text.Split('\n'));
                if (record.Count == 1) Recent.Add(record[0]);
            }
            catch (FormatException) { LogService.Warn("跳过损坏的取消固定记录"); }
        }
        return ParseFile(lines.Where(line => !IsRecent(line) && !IsCatalog(line)).ToArray());
    }

    private List<DockItem>? TryLoadBackup()
    {
        if (!File.Exists(BackupPath))
        {
            return null;
        }

        try
        {
            var items = ReadLayout(File.ReadAllLines(BackupPath, Encoding.UTF8));
            foreach (DockItem item in items)
            {
                item.RefreshAvailability();
            }
            LogService.Warn($"已从备份恢复 {items.Count} 个条目");
            return items;
        }
        catch (Exception ex)
        {
            LogService.Error("备用文件同样无法读取", ex);
            return null;
        }
    }

    /// <summary>
    /// 解析配置行。支持嵌套文件夹组：
    /// <code>
    /// 资源管理器	explorer.exe
    /// [g] 办公
    ///     记事本	notepad.exe
    ///     [g] 子组
    ///         计算器	calc.exe
    /// </code>
    /// 旧版无缩进、无 [g] 的文件按普通顶层条目解析，向后兼容。
    /// </summary>
    private static List<DockItem> ParseFile(string[] lines)
    {
        var roots = new List<DockItem>();
        var groups = new Stack<(int Depth, DockItem Group)>();

        foreach (string raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            int spaces = 0;
            while (spaces < raw.Length && raw[spaces] == ' ')
            {
                spaces++;
            }

            int depth = spaces / 4;
            string line = raw.Substring(spaces).TrimEnd();

            if (line.StartsWith("[g]", StringComparison.Ordinal) && !line.Contains("\t"))
            {
                string name = line.Substring(3).Trim();
                if (name.Length == 0)
                {
                    LogService.Warn("跳过没有名字的文件夹组行");
                    continue;
                }

                var group = new DockItem { Name = name, Children = new List<DockItem>() };
                Attach(roots, groups, depth, group);
                groups.Push((depth, group));
                continue;
            }

            string[] parts = line.Split('\t');
            if (parts.Length < 2)
            {
                LogService.Warn("跳过格式不正确的配置行：" + line);
                continue;
            }

            // 路径里可能含制表符替换后的内容，其余部分全部当路径。
            string path = string.Join("\t", parts, 1, parts.Length - 1);
            var item = new DockItem { Name = parts[0], Path = path };
            Attach(roots, groups, depth, item);
        }

        return roots;
    }

    private static void Attach(List<DockItem> roots, Stack<(int Depth, DockItem Group)> groups, int depth, DockItem item)
    {
        while (groups.Count > 0 && groups.Peek().Depth >= depth)
        {
            groups.Pop();
        }

        if (groups.Count == 0)
        {
            roots.Add(item);
        }
        else
        {
            groups.Peek().Group.Children!.Add(item);
        }
    }

    private static void Serialize(IEnumerable<DockItem> items, int depth, List<string> lines)
    {
        string indent = new string(' ', depth * 4);

        foreach (DockItem item in items)
        {
            if (item.IsGroup)
            {
                string groupName = (item.Name ?? string.Empty).Replace("\t", " ").Replace("\n", " ").Replace("\r", " ");
                lines.Add(indent + "[g] " + groupName);
                Serialize(item.Children!, depth + 1, lines);
                continue;
            }

            string name = (item.Name ?? string.Empty).Replace("\t", " ").Replace("\n", " ").Replace("\r", " ");
            string path = (item.Path ?? string.Empty).Replace("\t", " ").Replace("\n", " ").Replace("\r", " ");
            lines.Add(indent + name + "\t" + path);
        }
    }

    private static List<DockItem> CreateDefaults()
    {
        var list = new List<DockItem>
        {
            new() { Name = "资源管理器", Path = "explorer.exe", Icon = "📁" },
            new() { Name = "浏览器", Path = "msedge.exe", Icon = "🌐" },
            new() { Name = "记事本", Path = "notepad.exe", Icon = "📝" },
        };

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrEmpty(desktop) && Directory.Exists(desktop))
        {
            list.Add(new DockItem { Name = "桌面", Path = desktop, Icon = "📁" });
        }

        return list;
    }
}
