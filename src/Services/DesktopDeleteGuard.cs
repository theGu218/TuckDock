using System;
using System.Collections.Generic;
using System.IO;

namespace TuckDock.Services;

/// <summary>
/// 桌面删除的路径安全策略。允许删除的只有桌面目录下的直接子项（文件、快捷方式、真实文件夹），
/// 且目标不能是用户关键目录、系统目录、程序安装目录或盘符根目录。
/// 菜单是否显示删除和真正执行删除时共用这套判断，避免只靠 UI 拦截。
/// </summary>
internal static class DesktopDeleteGuard
{
    /// <summary>转为绝对路径并统一去掉末尾分隔符（盘符根目录保留 <c>C:\</c>）；非法路径返回 null。</summary>
    internal static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            string text = path!.Trim();
            if (!Path.IsPathRooted(text)) return null;
            string full = Path.GetFullPath(text);
            string root = Path.GetPathRoot(full) ?? string.Empty;
            if (full.Length > root.Length)
            {
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            return full;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>path 是否恰好是 directory 的直接子项（不相等，也不在更深层）。</summary>
    internal static bool IsDirectChild(string? path, string? directory)
    {
        string? target = NormalizePath(path);
        string? parent = NormalizePath(directory);
        if (target == null || parent == null) return false;
        string? actual = Path.GetDirectoryName(target);
        return actual != null && string.Equals(actual, parent, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>candidate 是否等于 target，或者是 target 的祖先目录。</summary>
    internal static bool IsSameOrAncestor(string? candidate, string? target)
    {
        string? c = NormalizePath(candidate);
        string? t = NormalizePath(target);
        if (c == null || t == null) return false;
        if (string.Equals(c, t, StringComparison.OrdinalIgnoreCase)) return true;
        string prefix = c.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
            ? c
            : c + Path.DirectorySeparatorChar;
        return t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDriveRoot(string normalized)
    {
        string? root = NormalizePath(Path.GetPathRoot(normalized));
        return root != null && string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> ProtectedDirectories(string? appDirectory, IEnumerable<string>? extraProtected)
    {
        var list = new List<string>();
        void Add(string? directory)
        {
            if (!string.IsNullOrWhiteSpace(directory)) list.Add(directory!);
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile)) Add(Path.Combine(profile!, "Downloads"));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Add(Environment.SystemDirectory);
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
        Add(appDirectory ?? AppDomain.CurrentDomain.BaseDirectory);
        if (extraProtected != null)
        {
            foreach (string directory in extraProtected) Add(directory);
        }
        return list;
    }

    /// <summary>目标本身属于受保护目录，或者是某个受保护目录的祖先目录。</summary>
    internal static bool IsProtectedPath(string? path, string? appDirectory = null, IEnumerable<string>? extraProtected = null)
    {
        string? target = NormalizePath(path);
        if (target == null) return true;
        if (IsDriveRoot(target)) return true;
        foreach (string directory in ProtectedDirectories(appDirectory, extraProtected))
        {
            string? guarded = NormalizePath(directory);
            if (guarded != null && IsSameOrAncestor(target, guarded)) return true;
        }
        return false;
    }

    /// <summary>按当前用户桌面判断是否允许删除。</summary>
    internal static bool CanDelete(string? path) => CanDelete(
        path,
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        AppDomain.CurrentDomain.BaseDirectory);

    /// <summary>
    /// 完整判断：目标必须是已存在的桌面直接子项，且不是受保护目录或必需目录的祖先。
    /// desktopDirectory/appDirectory 可注入，便于无 UI 单元测试。
    /// </summary>
    internal static bool CanDelete(string? path, string? desktopDirectory, string? appDirectory,
        IEnumerable<string>? extraProtected = null)
    {
        string? desktop = NormalizePath(desktopDirectory);
        string? target = NormalizePath(path);
        if (desktop == null || target == null) return false;
        if (IsSameOrAncestor(target, desktop)) return false;
        if (!IsDirectChild(target, desktop)) return false;
        if (!File.Exists(target) && !Directory.Exists(target)) return false;
        return !IsProtectedPath(target, appDirectory, extraProtected);
    }

    /// <summary>
    /// 拖放归档到真实目录的来源安全保护：
    /// 禁止移走受保护目录（系统/用户关键/程序目录等），也禁止把非桌面位置的 .exe 程序本体
    /// （如安装目录里的可执行文件）物理移进其他文件夹，避免误拖合并分组时弄坏已安装软件。
    /// </summary>
    internal static bool CanArchiveSource(string? path, bool isDirectory, string? desktopDirectory = null, string? appDirectory = null)
    {
        string? full = NormalizePath(path);
        if (full == null) return false;
        string desktop = desktopDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (IsSameOrAncestor(full, desktop) || IsProtectedPath(full, appDirectory)) return false;
        if (!isDirectory && string.Equals(Path.GetExtension(full), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            if (!IsDirectChild(full, desktop)) return false;
        }
        return true;
    }
}
