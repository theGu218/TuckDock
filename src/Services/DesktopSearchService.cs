using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace TuckDock.Services;

/// <summary>
/// 桌面 Office 文件搜索（c8）。
/// 只检索桌面范围（含子目录）的 .docx / .xlsx / .pptx，
/// 不做全盘搜索（用户已有 Everything）。
/// </summary>
public static class DesktopSearchService
{
    private static readonly HashSet<string> OfficeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".docx",
        ".xlsx",
        ".pptx",
    };

    /// <summary>桌面目录（可能不存在，例如重定向到 OneDrive 后仍能取到）。</summary>
    public static string DesktopDirectory =>
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// <summary>扩展名是否属于要检索的 Office 文件。</summary>
    public static bool IsOfficeFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string extension = Path.GetExtension(path);
        return OfficeExtensions.Contains(extension);
    }

    /// <summary>文件名是否匹配关键字（空关键字 = 全部匹配，忽略大小写）。</summary>
    public static bool Matches(string path, string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return true;
        }

        string name = Path.GetFileName(path);
        return name.IndexOf(keyword!.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal sealed class ScanResult
    {
        internal List<string> Files = new();
        internal bool Truncated;
        internal int SkippedDirs;
    }

    /// <summary>
    /// 逐目录容错_walk：单个目录无权/异常只跳过该目录；跳过重解析点；限制深度；
    /// 达到上限标记 Truncated 而不是静默截断；支持取消。
    /// </summary>
    internal static ScanResult Scan(string root, int limit = 500, int maxDepth = 6, CancellationToken token = default)
    {
        var result = new ScanResult();
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            LogService.Warn("桌面目录不可用，搜索返回空结果：" + root);
            return result;
        }
        var pending = new Stack<(string Dir, int Depth)>();
        pending.Push((root, 0));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (pending.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var (dir, depth) = pending.Pop();
            if (!seen.Add(dir)) continue;
            try
            {
                foreach (string file in Directory.EnumerateFiles(dir))
                {
                    if (!IsOfficeFile(file)) continue;
                    result.Files.Add(file);
                    if (result.Files.Count >= limit) { result.Truncated = true; pending.Clear(); break; }
                }
                if (result.Truncated || depth >= maxDepth) continue;
                foreach (string sub in Directory.EnumerateDirectories(dir))
                {
                    try
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                    pending.Push((sub, depth + 1));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                result.SkippedDirs++;
                LogService.Warn("跳过无法读取的搜索目录：" + dir + " " + ex.Message);
            }
        }
        result.Files.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }
}
