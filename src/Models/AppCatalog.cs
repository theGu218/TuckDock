using System;
using System.Collections.Generic;
using System.Linq;
using TuckDock.Services;

namespace TuckDock.Models;

// 清单和主栏的排序、分组相互独立。按入口路径去重，保留指向同一程序的不同参数快捷方式。
internal static class AppCatalog
{
    internal static bool IsApp(string path) =>
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ||
        path is "ms-settings:" or "ms-screenclip:";

    internal static List<DockItem>? Parent(List<DockItem> list, DockItem item)
    {
        if (list.Contains(item)) return list;
        foreach (var group in list)
            if (group.Children is { } children && Parent(children, item) is { } parent) return parent;
        return null;
    }

    internal static List<DockItem> Search(List<DockItem> catalog, string query)
    {
        string term = query.Trim();
        if (term.Length == 0) return new List<DockItem>();
        var matches = DockTree.Leaves(catalog)
            .Where(i => i.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(i => i.IsMissing)
            .ThenByDescending(i => i.Name.StartsWith(term, StringComparison.OrdinalIgnoreCase))
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var validNames = new HashSet<string>(
            matches.Where(i => !i.IsMissing).Select(i => i.Name.Trim()),
            StringComparer.OrdinalIgnoreCase);
        return matches.Where(i => !i.IsMissing || !validNames.Contains(i.Name.Trim())).ToList();
    }

    /// <summary>生成应用的真实目标去重键：.url 按 URL，.lnk/.exe 按目标程序（宿主带参时拼参数），其余回退路径。</summary>
    internal static string TargetKey(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string trimmed = path.Trim();
        if (trimmed.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
        {
            var plan = ShortcutResolver.For(trimmed);
            if (!string.IsNullOrWhiteSpace(plan.Url)) return "url:" + plan.Url!.Trim();
        }
        else if (trimmed.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var plan = ShortcutResolver.For(trimmed);
            if (!string.IsNullOrWhiteSpace(plan.TargetExe))
            {
                string exe = plan.TargetExe!.Trim();
                if (ProgramShortcuts.IsHostExecutable(exe) && !string.IsNullOrWhiteSpace(plan.Arguments))
                    return "exe:" + exe + "|" + plan.Arguments!.Trim();
                return "exe:" + exe;
            }
        }
        else if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return "exe:" + trimmed;
        }
        return "path:" + trimmed;
    }

    /// <summary>
    /// 跨「我的应用」与「全部应用（开始菜单源）」联合搜索：
    /// 1) 有效项按路径与真实目标去重，「我的应用」有效项排在最前；
    /// 2) 若存在同名有效条目，自动隐藏同名的失效灰条目（避免坏项与好项重复出现）；
    /// 3) 其余无同名替代的失效条目排在所有有效项之后，不再抢占首项与回车启动位。
    /// </summary>
    internal static List<DockItem> SearchCombined(List<DockItem> catalog, IEnumerable<ScanEntry> source, string query, bool includeAuxiliary = false)
    {
        string term = query.Trim();
        if (term.Length == 0) return new List<DockItem>();

        var mine = Search(catalog, term);
        var mineValid = mine.Where(i => !i.IsMissing).ToList();
        var mineMissing = mine.Where(i => i.IsMissing).ToList();

        var seenPaths = new HashSet<string>(mineValid.Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        var seenTargets = new HashSet<string>(mineValid.Select(i => TargetKey(i.Path)).Where(k => k.Length > 0), StringComparer.OrdinalIgnoreCase);
        var extra = source
            .Where(e => (includeAuxiliary || !e.IsAuxiliary) &&
                        e.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 &&
                        seenPaths.Add(e.Path) &&
                        seenTargets.Add(TargetKey(e.Path)))
            .OrderByDescending(e => e.Name.StartsWith(term, StringComparison.OrdinalIgnoreCase))
            .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => e.ToItem())
            .ToList();

        var validNames = new HashSet<string>(
            mineValid.Select(i => i.Name.Trim()).Concat(extra.Select(i => i.Name.Trim())),
            StringComparer.OrdinalIgnoreCase);

        var result = new List<DockItem>(mineValid.Count + extra.Count + mineMissing.Count);
        result.AddRange(mineValid);
        result.AddRange(extra);
        result.AddRange(mineMissing.Where(i => !validNames.Contains(i.Name.Trim())));
        return result;
    }

    /// <summary>清理清单中已失效（IsMissing）的叶子条目（仅移出清单，不删磁盘文件，不删已有分组）。</summary>
    internal static int RemoveMissing(List<DockItem> catalog)
    {
        int removed = 0;
        void Walk(List<DockItem> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var item = list[i];
                if (item.IsGroup) Walk(item.Children!);
                else if (item.IsMissing) { list.RemoveAt(i); removed++; }
            }
        }
        Walk(catalog);
        return removed;
    }

    internal static DockItem? ForPin(DockItem item, List<DockItem> pins, Func<string, string> resolve)
    {
        var known = new HashSet<string>(DockTree.Leaves(pins).Select(i => resolve(i.Path)), StringComparer.OrdinalIgnoreCase);
        var copy = DockTree.Snapshot(new[] { item });
        bool Duplicate(DockItem entry)
        {
            if (entry.Children == null) return !known.Add(resolve(entry.Path));
            entry.Children.RemoveAll(Duplicate);
            return entry.Children.Count == 0;
        }
        return Duplicate(copy[0]) ? null : copy[0];
    }

    internal static void Relocate(List<DockItem> catalog, string from, string to)
    {
        foreach (var item in DockTree.Leaves(catalog))
            if (string.Equals(item.Path, from, StringComparison.OrdinalIgnoreCase)) item.Path = to;
    }

    internal static void Include(List<DockItem> catalog, IEnumerable<DockItem> incoming, List<DockItem>? before = null)
    {
        var known = new HashSet<string>(DockTree.Leaves(catalog).Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        if (before != null) known.UnionWith(DockTree.Leaves(before).Select(i => i.Path));
        void Append(List<DockItem> target, IEnumerable<DockItem> source)
        {
            foreach (var item in source)
            {
                if (item.Children is { } children)
                {
                    // 首次复制保留原始结构。以后往同一组中添加时不要反复新建同名组。
                    var existing = before == null ? null :
                        target.FirstOrDefault(i => i.IsGroup && i.Name == item.Name)?.Children;
                    var copy = existing ?? new List<DockItem>();
                    Append(copy, children);
                    if (existing == null && copy.Count > 0) target.Add(new DockItem { Name = item.Name, Children = copy });
                }
                else if (IsApp(item.Path) && known.Add(item.Path))
                    target.Add(new DockItem { Name = item.Name, Path = item.Path, IsMissing = item.IsMissing });
            }
        }
        Append(catalog, incoming);
    }

    /// <summary>判断清单中是否已收录指定路径或指向同一目标的应用（跨所有嵌套分组）。</summary>
    internal static bool ContainsPath(List<DockItem> catalog, string path)
    {
        string target = TargetKey(path);
        return DockTree.Leaves(catalog).Any(i =>
            string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase) ||
            (target.Length > 0 && string.Equals(TargetKey(i.Path), target, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>按路径移除清单叶子（不删磁盘文件与主栏固定）。</summary>
    internal static int RemovePaths(List<DockItem> catalog, IEnumerable<string> paths, IEnumerable<string>? pruneGroups = null)
    {
        var set = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        var prune = pruneGroups == null ? null : new HashSet<string>(pruneGroups, StringComparer.OrdinalIgnoreCase);
        int removed = 0;
        void Walk(List<DockItem> list, string prefix)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var item = list[i];
                if (item.IsGroup)
                {
                    string path = prefix.Length == 0 ? item.Name : prefix + "\\" + item.Name;
                    Walk(item.Children!, path);
                    if (item.Children!.Count == 0 && prune != null && prune.Contains(path)) list.RemoveAt(i);
                }
                else if (set.Contains(item.Path))
                {
                    list.RemoveAt(i);
                    removed++;
                }
            }
        }
        Walk(catalog, "");
        return removed;
    }
}
