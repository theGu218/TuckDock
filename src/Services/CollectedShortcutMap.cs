using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TuckDock.Services;

/// <summary>
/// 记录被 Collect 从桌面移入收纳目录的快捷方式：原桌面绝对路径 → 收纳目录绝对路径。
/// WatchDesktop 用它在桌面文件“消失”时判断是正常收纳而不是用户删除，并在还原后清理映射。
/// 不改动任何磁盘文件，只维护一份辅助清单（DataDirectory\desktop-collected.txt）。
/// </summary>
internal sealed class CollectedShortcutMap
{
    private const string FileName = "desktop-collected.txt";
    private readonly Dictionary<string, string> _entries = new(StringComparer.OrdinalIgnoreCase);

    internal CollectedShortcutMap(string dataDirectory)
    {
        FilePath = Path.Combine(dataDirectory, FileName);
    }

    internal string FilePath { get; }

    internal int Count => _entries.Count;

    internal void Load()
    {
        _entries.Clear();
        try
        {
            if (!File.Exists(FilePath)) return;
            foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                string line = raw.TrimEnd('\r', '\n');
                if (line.Length == 0) continue;
                int split = line.IndexOf('\t');
                if (split <= 0 || split >= line.Length - 1) continue;
                string from = Key(line.Substring(0, split).Trim());
                string to = Key(line.Substring(split + 1).Trim());
                if (from.Length > 0 && to.Length > 0) _entries[from] = to;
            }
        }
        catch (Exception ex)
        {
            LogService.Warn("读取桌面收纳映射失败：" + ex.Message);
        }
    }

    /// <summary>记录映射；返回是否真的修改了映射。</summary>
    internal bool Record(string desktopPath, string storedPath)
    {
        string from = Key(desktopPath);
        string to = Key(storedPath);
        if (from.Length == 0 || to.Length == 0) return false;
        if (_entries.TryGetValue(from, out string? existing)
            && string.Equals(existing, to, StringComparison.OrdinalIgnoreCase)) return false;
        _entries[from] = to;
        return true;
    }

    internal bool TryGetStored(string desktopPath, out string storedPath)
    {
        storedPath = string.Empty;
        string from = Key(desktopPath);
        if (from.Length == 0 || !_entries.TryGetValue(from, out string? stored)) return false;
        storedPath = stored;
        return true;
    }

    /// <summary>
    /// 找一个桌面路径对应的收纳文件。优先使用记录（可识别重名时追加序号的文件），
    /// 没有记录（例如映射文件丢失或应用异常退出）时退回到收纳目录中的同名快捷方式。
    /// </summary>
    internal string? FindStored(string desktopPath, string collectDirectory)
    {
        if (string.IsNullOrWhiteSpace(desktopPath) || string.IsNullOrWhiteSpace(collectDirectory)) return null;
        if (TryGetStored(desktopPath, out string mapped) && File.Exists(mapped)) return mapped;

        if (!ShortcutStore.IsShortcut(desktopPath)) return null;
        string name = Path.GetFileName(desktopPath);
        if (string.IsNullOrWhiteSpace(name)) return null;
        string candidate;
        try
        {
            candidate = Path.GetFullPath(Path.Combine(collectDirectory, name));
        }
        catch (Exception)
        {
            return null;
        }
        if (!File.Exists(candidate) || IsMappedToOtherDesktop(candidate, desktopPath)) return null;
        Record(desktopPath, candidate);
        return candidate;
    }

    private bool IsMappedToOtherDesktop(string storedPath, string desktopPath)
    {
        string stored = Key(storedPath);
        string from = Key(desktopPath);
        foreach (var pair in _entries)
        {
            if (!string.Equals(pair.Key, from, StringComparison.OrdinalIgnoreCase)
                && string.Equals(pair.Value, stored, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    internal bool ForgetByStored(string storedPath)
    {
        string stored = Key(storedPath);
        if (stored.Length == 0) return false;
        var keys = _entries.Where(pair => string.Equals(pair.Value, stored, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key).ToList();
        foreach (string key in keys) _entries.Remove(key);
        return keys.Count > 0;
    }

    internal bool ForgetByDesktop(string desktopPath)
    {
        string from = Key(desktopPath);
        return from.Length > 0 && _entries.Remove(from);
    }

    internal void Save()
    {
        string temp = FilePath + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string[] lines = _entries
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => pair.Key + "\t" + pair.Value)
                .ToArray();
            File.WriteAllLines(temp, lines, new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, null, true);
            else File.Move(temp, FilePath);
        }
        catch (Exception ex)
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
            LogService.Warn("保存桌面收纳映射失败：" + ex.Message);
        }
    }

    /// <summary>路径统一用于字典比较；不是绝对路径时按原文本去哈希。</summary>
    private static string Key(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        string trimmed = path!.Trim();
        string? normalized = DesktopDeleteGuard.NormalizePath(trimmed);
        return normalized ?? trimmed;
    }
}
