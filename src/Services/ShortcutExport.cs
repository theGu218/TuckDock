using System;
using System.IO;
using System.Runtime.InteropServices;
using TuckDock.Models;

namespace TuckDock.Services;

internal static class ShortcutExport
{
    internal static string Resolve(string path)
    {
        if (Path.IsPathRooted(path) || path.Contains(":")) return path;
        if (path.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), path);
        if (path.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var root in new[]{Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData})
            {
                string edge = Path.Combine(Environment.GetFolderPath(root), @"Microsoft\Edge\Application\msedge.exe");
                if (File.Exists(edge)) return edge;
            }
        }
        string system = Path.Combine(Environment.SystemDirectory, path);
        return File.Exists(system) ? system : path;
    }

    internal static string Target(string path) => ReadTarget(path, forIcon: false);

    /// <summary>判断解析后的应用键是否可对应运行中窗口（本地 exe 或商店应用 aumid:）。</summary>
    internal static bool IsAppKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) &&
        (key!.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("aumid:", StringComparison.OrdinalIgnoreCase));

    /// <summary>规范化 Shell IDList 或属性存储返回的应用标识，提取 aumid: 键。</summary>
    internal static string? NormalizeAumid(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string text = raw!.Trim();
        const string appsPrefix = @"shell:AppsFolder\";
        if (text.StartsWith(appsPrefix, StringComparison.OrdinalIgnoreCase))
            text = text.Substring(appsPrefix.Length);
        if (text.StartsWith("::{", StringComparison.Ordinal))
        {
            int slash = text.LastIndexOf('\\');
            if (slash >= 0 && slash + 1 < text.Length) text = text.Substring(slash + 1);
        }
        if (text.Length == 0 || text.IndexOf('!') <= 0 || text.Contains(@":\") || text.StartsWith(@"\\", StringComparison.Ordinal))
            return null;
        return "aumid:" + text;
    }

    private static readonly System.Collections.Generic.HashSet<string> ShellHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe",
        "svchost.exe", "services.exe", "wininit.exe", "wt.exe", "rundll32.exe", "dllhost.exe",
    };

    private static readonly System.Collections.Generic.HashSet<string> SharedRoots = BuildSharedRoots();

    private static System.Collections.Generic.HashSet<string> BuildSharedRoots()
    {
        var set = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            try { set.Add(Path.GetFullPath(dir).TrimEnd('\\')); }
            catch { /* 忽略非法路径 */ }
        }
        foreach (var f in new[]
        {
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.System,
            Environment.SpecialFolder.SystemX86,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonProgramFiles,
            Environment.SpecialFolder.CommonProgramFilesX86,
            Environment.SpecialFolder.Desktop,
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.CommonDesktopDirectory,
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.CommonApplicationData,
        })
            Add(Environment.GetFolderPath(f));
        Add(Path.GetTempPath());
        return set;
    }

    /// <summary>判断祖先进程是否与子窗口进程处于同一独立应用安装目录树下（如 Steam\steam.exe -> Steam\bin\cef\...\steamwebhelper.exe）。</summary>
    internal static bool IsSameInstallTree(string parentExe, string childExe)
    {
        if (string.IsNullOrWhiteSpace(parentExe) || string.IsNullOrWhiteSpace(childExe)) return false;
        if (parentExe.Equals(childExe, StringComparison.OrdinalIgnoreCase)) return false;
        if (!parentExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            !childExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        string parentName = Path.GetFileName(parentExe);
        if (ShellHosts.Contains(parentName)) return false;
        string? parentDirRaw = Path.GetDirectoryName(parentExe);
        string? childDirRaw = Path.GetDirectoryName(childExe);
        if (string.IsNullOrWhiteSpace(parentDirRaw) || string.IsNullOrWhiteSpace(childDirRaw)) return false;
        string parentDir, childDir;
        try
        {
            parentDir = Path.GetFullPath(parentDirRaw).TrimEnd('\\');
            childDir = Path.GetFullPath(childDirRaw).TrimEnd('\\');
        }
        catch { return false; }
        // 拒绝盘符根目录、系统目录和公共共享目录（防止把桌面/系统目录下的无关程序误合并）。
        if (parentDir.Length <= 3 || SharedRoots.Contains(parentDir)) return false;
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        if (!string.IsNullOrEmpty(winDir) && parentDir.StartsWith(winDir + "\\", StringComparison.OrdinalIgnoreCase)) return false;
        return childDir.Equals(parentDir, StringComparison.OrdinalIgnoreCase) ||
               childDir.StartsWith(parentDir + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>沿父进程链向上查找同安装目录树下的最高主程序路径（纯函数便于单测）。</summary>
    internal static string ResolveOwnerPath(int pid, string childExe, Func<int, int> getParentPid, Func<int, string?> getExePath)
    {
        string owner = "";
        int current = pid;
        var visited = new System.Collections.Generic.HashSet<int> { pid };
        for (int depth = 0; depth < 6; depth++)
        {
            int parent = getParentPid(current);
            if (parent <= 0 || !visited.Add(parent)) break;
            string? parentExe = getExePath(parent);
            if (!string.IsNullOrEmpty(parentExe) && IsSameInstallTree(parentExe!, childExe))
                owner = parentExe!;
            current = parent;
        }
        return owner;
    }

    /// <summary>统一匹配固定项应用键与运行窗口的 exe 路径、归属主程序路径或商店 AUMID。</summary>
    internal static bool MatchesAppKey(string? key, string windowPath, string ownerPath, string aumid)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        if (key!.StartsWith("aumid:", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrEmpty(aumid) && aumid.Equals(key.Substring(6), StringComparison.OrdinalIgnoreCase);
        return windowPath.Equals(key, StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrEmpty(ownerPath) && ownerPath.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 判断快捷方式参数是否仅为无害来源标记（如 Chrome 安装器附带的 --source-shortcut-location=desktop）。
    /// 带实质功能参数（如 --app=...、--profile-directory=...、/k ...）返回 false，保留快捷方式独立性。
    /// </summary>
    internal static bool IsBenignArguments(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return true;
        foreach (string token in arguments!.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string lower = token.Trim('"').ToLowerInvariant();
            bool benign = lower.StartsWith("--source-shortcut-location=", StringComparison.Ordinal) ||
                          lower.StartsWith("--launch-from=", StringComparison.Ordinal) ||
                          lower is "--from-desktop" or "--from-start-menu" or "--from-shortcut" or "--from-taskbar";
            if (!benign) return false;
        }
        return true;
    }

    // 仅当快捷方式未指定图标时，才尝试从其本地 EXE 获取更清晰的图像。
    internal static string? IconTarget(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || path.Length < 3 || path[1] != ':')
            return null;
        string target = ReadTarget(path, forIcon: true);
        return target.Length > 2 && target[1] == ':' && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? target : null;
    }

    private static string ReadTarget(string path, bool forIcon)
    {
        object? shell = null, link = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!);
            link = ((dynamic)shell).CreateShortcut(path);
            string? target = ((dynamic)link).TargetPath;
            if (!string.IsNullOrWhiteSpace(target)) target = Environment.ExpandEnvironmentVariables(target!);
            if (forIcon)
            {
                string? location = ((dynamic)link).IconLocation;
                return string.IsNullOrWhiteSpace(location) || location == ",0" || location == ", 0"
                    ? target ?? path : path;
            }
            string? arguments = ((dynamic)link).Arguments;
            if (string.IsNullOrWhiteSpace(target))
            {
                string? aumid = TryReadShellAumid(path);
                return aumid ?? path;
            }
            return !IsBenignArguments(arguments) ? path : target!;
        }
        catch (Exception ex) { LogService.Warn(ex.Message); return path; }
        finally
        {
            if (link != null) Marshal.ReleaseComObject(link);
            if (shell != null) Marshal.ReleaseComObject(shell);
        }
    }

    /// <summary>
    /// 读取 Microsoft Store / MSIX 快捷方式（TargetPath 为空）的 AppUserModelID，
    /// 以便与运行中商店应用窗口精准合并。
    /// </summary>
    internal static string? TryReadShellAumid(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath)) return null;
        object? obj = null;
        IntPtr pidl = IntPtr.Zero;
        try
        {
            var clsid = new Guid("00021401-0000-0000-C000-000000000046");
            Type? type = Type.GetTypeFromCLSID(clsid);
            if (type == null) return null;
            obj = Activator.CreateInstance(type);
            if (obj is not IPersistFile persist || persist.Load(lnkPath, 0) != 0) return null;

            if (obj is IPropertyStore store)
            {
                var key = new PropertyKey { Fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = 5 };
                if (store.GetValue(ref key, out var pv) == 0)
                {
                    try
                    {
                        if (pv.Vt == 31 && pv.P1 != IntPtr.Zero)
                        {
                            string? fromStore = NormalizeAumid(Marshal.PtrToStringUni(pv.P1));
                            if (fromStore != null) return fromStore;
                        }
                    }
                    finally { PropVariantClear(ref pv); }
                }
            }

            if (obj is IShellLinkW shellLink)
            {
                shellLink.GetIDList(out pidl);
                if (pidl != IntPtr.Zero)
                {
                    const uint SigdnDesktopAbsoluteParsing = 0x80028000;
                    if (SHGetNameFromIDList(pidl, SigdnDesktopAbsoluteParsing, out IntPtr pName) == 0 && pName != IntPtr.Zero)
                    {
                        try { return NormalizeAumid(Marshal.PtrToStringUni(pName)); }
                        finally { CoTaskMemFree(pName); }
                    }
                }
            }
            return null;
        }
        catch (Exception ex) { LogService.Warn("读取商店快捷方式标识失败：" + ex.Message); return null; }
        finally
        {
            if (pidl != IntPtr.Zero) CoTaskMemFree(pidl);
            if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey { public Guid Fmtid; public uint Pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant { public ushort Vt, R1, R2, R3; public IntPtr P1, P2; }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        [PreserveSig] int GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PropertyKey pkey);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pv);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetNameFromIDList(IntPtr pidl, uint sigdnName, out IntPtr ppszName);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    internal static string Write(DockItem item, string directory)
    {
        if (ShortcutStore.IsShortcut(item.Path)) return ShortcutStore.Transfer(item.Path, directory, false);
        string name = item.Name;
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        string dest = ShortcutStore.Available(directory, name + ".lnk");
        object? shell = null, link = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!);
            link = ((dynamic)shell).CreateShortcut(dest);
            ((dynamic)link).TargetPath = Resolve(item.Path);
            ((dynamic)link).Save();
            if (!File.Exists(dest)) throw new IOException("快捷方式未创建。");
            return dest;
        }
        finally
        {
            if (link != null) Marshal.ReleaseComObject(link);
            if (shell != null) Marshal.ReleaseComObject(shell);
        }
    }
}
