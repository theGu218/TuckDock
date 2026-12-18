using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using TuckDock.Models;
using TuckDock.Services;
using static TuckDock.Services.Strings;

namespace TuckDock.Views;

public partial class DockWindow
{
    /// <summary>注册表 ShellNew 的一项（对应 Explorer 右键“新建”里的一个类型）。</summary>
    internal sealed class NewItemDef
    {
        internal string Ext = "";
        internal string Label = "";
        internal string? Template;
        internal byte[]? Data;
        internal string? Command;
        internal bool NullFile;
    }

    // 与系统“新建”菜单保持一致的类型顺序（按扩展名排列）
    private static readonly string[] NewExtensions =
    {
        ".bmp", ".doc", ".docx", ".pdfwpsshellnew", ".ppt", ".pptx", ".pptxwpsaicreateshellnew",
        ".rtf", ".txt", ".xls", ".xlsx", ".zip"
    };

    /// <summary>把「新建」子菜单条目填进 items：文件夹、快捷方式，以及注册表 ShellNew 里的各文档类型。</summary>
    internal void FillNewMenu(DockItem? group, ItemCollection items)
    {
        var folder = new MenuItem { Header = L("文件夹", "Folder") };
        SetMenuIcon(folder, ShellIcon("folder", 0x10, true));   // FILE_ATTRIBUTE_DIRECTORY
        folder.Click += (_, _) => CreateDesktopItem(group, "folder");
        items.Add(folder);
        var shortcut = new MenuItem { Header = L("快捷方式", "Shortcut") };
        SetMenuIcon(shortcut, ShellIcon("new.lnk", 0x80, true)); // FILE_ATTRIBUTE_NORMAL
        shortcut.Click += (_, _) => CreateDesktopShortcut(group);
        items.Add(shortcut);
        items.Add(new Separator());
        foreach (var def in NewItemDefs())
        {
            var captured = def;
            var entry = new MenuItem { Header = def.Label };
            SetMenuIcon(entry, IconForDef(def));
            entry.Click += (_, _) => CreateFromDef(group, captured);
            items.Add(entry);
        }
    }

    private static ImageSource? IconForDef(NewItemDef def)
    {
        try
        {
            if (!string.IsNullOrEmpty(def.Command))
            {
                string exe = SplitCommand(Environment.ExpandEnvironmentVariables(def.Command!), out _);
                if (exe.Length > 0 && File.Exists(exe))
                {
                    var icon = IconService.GetIcon(exe);
                    if (icon != null) return icon;
                }
            }
            if (def.Template != null && File.Exists(def.Template))
            {
                var icon = IconService.GetIcon(def.Template);
                if (icon != null) return icon;
            }
            return ShellIcon("file" + def.Ext, 0x80, true);   // 按扩展名取系统关联图标
        }
        catch (Exception ex)
        {
            LogService.Warn("读取新建菜单图标失败：" + ex.Message);
            return null;
        }
    }

    private static void SetMenuIcon(MenuItem item, ImageSource? source)
    {
        if (source == null) return;
        item.Icon = new Image { Source = source, Width = 16, Height = 16 };
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    /// <summary>取系统外壳图标：useAttributes 时只按名字/扩展名判类型（文件不必存在）。</summary>
    private static ImageSource? ShellIcon(string name, uint attributes, bool useAttributes)
    {
        try
        {
            var info = new SHFILEINFO();
            uint flags = 0x100u | (useAttributes ? 0x10u : 0u);   // SHGFI_ICON | SHGFI_USEFILEATTRIBUTES
            IntPtr result = SHGetFileInfo(name, attributes, ref info, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), flags);
            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                if (source.CanFreeze) source.Freeze();
                return source;
            }
            finally { DestroyIcon(info.hIcon); }
        }
        catch (Exception ex)
        {
            LogService.Warn("读取 shell 图标失败：" + ex.Message);
            return null;
        }
    }

    private static RegistryKey? FindShellNew(string ext)
    {
        try
        {
            using var extKey = Registry.ClassesRoot.OpenSubKey(ext);
            if (extKey == null) return null;
            var direct = extKey.OpenSubKey("ShellNew");
            if (direct != null) return direct;
            if (extKey.GetValue("") is string progId && progId.Length > 0)
            {
                var fromProgId = Registry.ClassesRoot.OpenSubKey(progId + "\\ShellNew");
                if (fromProgId != null) return fromProgId;
            }
            foreach (string sub in extKey.GetSubKeyNames())
            {
                var nested = extKey.OpenSubKey(sub + "\\ShellNew");
                if (nested != null) return nested;
            }
        }
        catch (Exception ex) { LogService.Warn("读取 ShellNew 失败：" + ex.Message); }
        return null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(int flags, int str, string assoc, string? extra, StringBuilder output, ref int length);

    private static string FriendlyName(string ext)
    {
        try
        {
            var sb = new StringBuilder(512);
            int n = sb.Capacity;
            if (AssocQueryString(0, 3, ext, null, sb, ref n) == 0 && sb.Length > 0) return sb.ToString();
        }
        catch (Exception ex) { LogService.Warn("读取类型名称失败：" + ex.Message); }
        return ext.TrimStart('.').ToUpperInvariant();
    }

    internal List<NewItemDef> NewItemDefs()
    {
        var list = new List<NewItemDef>();
        foreach (string ext in NewExtensions)
        {
            // 新版记事本 / 画图是通过打包应用清单注册的，注册表里没有 ShellNew，这里内置
            if (ext == ".txt")
            {
                list.Add(new NewItemDef { Ext = ".txt", Label = L("文本文档", "Text document"), NullFile = true });
                continue;
            }
            if (ext == ".bmp")
            {
                list.Add(new NewItemDef { Ext = ".bmp", Label = L("BMP 图像", "Bitmap image"), NullFile = true });
                continue;
            }
            using var sn = FindShellNew(ext);
            if (sn == null) continue;
            var names = sn.GetValueNames();
            if (names.Any(n => n.Equals("Handler", StringComparison.OrdinalIgnoreCase))) continue; // .lnk 等需要专用处理器，跳过
            string? command = sn.GetValue("Command") as string;
            if (command != null && command.Contains("%1")) continue; // 需要文件参数的命令不进菜单
            string? template = sn.GetValue("FileName") as string;
            if (!string.IsNullOrEmpty(template))
            {
                template = Environment.ExpandEnvironmentVariables(template!);
                if (!File.Exists(template)) template = null;
            }
            var data = sn.GetValue("Data") as byte[];
            list.Add(new NewItemDef
            {
                Ext = ext,
                Label = FriendlyName(ext),
                Template = string.IsNullOrEmpty(template) ? null : template,
                Data = data,
                Command = command,
                NullFile = names.Any(n => n.Equals("NullFile", StringComparison.OrdinalIgnoreCase)),
            });
        }
        return list;
    }

    private void CreateFromDef(DockItem? group, NewItemDef def)
    {
        if (!string.IsNullOrEmpty(def.Command)) { RunShellCommand(def.Command!); return; }
        string root = DesktopRoot;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
        string path, name;
        try
        {
            name = UniqueName(root, L("新建 ", "New ") + def.Label, def.Ext, out path);
            if (def.Template != null) File.Copy(def.Template, path);
            else if (def.Data != null) File.WriteAllBytes(path, def.Data);
            else if (def.Ext.Equals(".docx", StringComparison.OrdinalIgnoreCase)) WriteEmptyDocx(path);
            else if (def.Ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase)) File.WriteAllBytes(path, MinimalBmp());
            else File.WriteAllBytes(path, Array.Empty<byte>());
        }
        catch (Exception ex)
        {
            Warn(L($"新建失败：{ex.Message}", $"Create failed: {ex.Message}"));
            return;
        }
        RegisterCreated(group, name, path);
    }

    private static void RunShellCommand(string command)
    {
        try
        {
            string cmd = Environment.ExpandEnvironmentVariables(command).Trim();
            string exe = SplitCommand(cmd, out string args);
            if (!File.Exists(exe)) { Warn(L("找不到程序：", "Program not found: ") + exe); return; }
            LogService.Info("已请求新建： " + exe);
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Warn(L($"启动失败：{ex.Message}", $"Launch failed: {ex.Message}"));
        }
    }

    /// <summary>把 "C:\x.exe" /arg… 或 C:\x.exe /arg… 拆成程序与参数。</summary>
    private static string SplitCommand(string command, out string args)
    {
        string cmd = command.Trim();
        string exe;
        if (cmd.StartsWith("\""))
        {
            int end = cmd.IndexOf('"', 1);
            if (end < 0) { exe = cmd.Trim('"'); args = ""; }
            else { exe = cmd.Substring(1, end - 1); args = cmd.Substring(end + 1).Trim(); }
        }
        else
        {
            int sp = cmd.IndexOf(' ');
            exe = sp < 0 ? cmd : cmd.Substring(0, sp);
            args = sp < 0 ? "" : cmd.Substring(sp + 1).Trim();
        }
        return exe;
    }

    /// <summary>在桌面根目录新建文件夹，并挂入当前虚拟文件夹、同步进应用中心。</summary>
    internal DockItem? CreateDesktopItem(DockItem? group, string kind)
    {
        string root = DesktopRoot;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return null;
        string name, path;
        try
        {
            name = UniqueName(root, L("新建文件夹", "New folder"), "", out path);
            Directory.CreateDirectory(path);
        }
        catch (Exception ex)
        {
            Warn(L($"新建失败：{ex.Message}", $"Create failed: {ex.Message}"));
            return null;
        }
        return RegisterCreated(group, name, path);
    }

    private void CreateDesktopShortcut(DockItem? group)
    {
        string root = DesktopRoot;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
        var picker = new OpenFileDialog
        {
            Title = L("选择快捷方式的目标", "Choose shortcut target"),
            Filter = L("所有文件|*.*", "All files|*.*"),
            CheckFileExists = true,
            Multiselect = false,
        };
        if (picker.ShowDialog(this) != true) return;
        string target = picker.FileName;
        string name, path;
        try
        {
            name = UniqueName(root, Path.GetFileNameWithoutExtension(target) + L(" - 快捷方式", " - Shortcut"), ".lnk", out path);
            object? shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!);
            try
            {
                var link = ((dynamic)shell!).CreateShortcut(path);
                ((dynamic)link).TargetPath = target;
                ((dynamic)link).Save();
            }
            finally { if (shell != null) Marshal.ReleaseComObject(shell); }
        }
        catch (Exception ex)
        {
            Warn(L($"创建快捷方式失败：{ex.Message}", $"Shortcut failed: {ex.Message}"));
            return;
        }
        RegisterCreated(group, name, path);
    }

    private DockItem? RegisterCreated(DockItem? group, string name, string path)
    {
        LogService.Info("已新建 " + path);
        var item = new DockItem { Name = name, Path = path };
        item.RefreshAvailability();
        Edit(() =>
        {
            var target = group ?? _items.FirstOrDefault(i => i.IsGroup && i.Name == ResolveWatchFolder(Settings));
            if (target?.Children != null && !target.Children.Any(c => string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase)))
                target.Children.Add(new DockItem { Name = item.Name, Path = path });
            if (!DockTree.Leaves(Catalog).Any(c => string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase)))
                Catalog.Add(new DockItem { Name = item.Name, Path = path });
        }, undoable: false);
        return item;
    }

    /// <summary>删除一个条目：仅允许删除桌面直接子项，真实文件/文件夹移到回收站。</summary>
    internal void DeleteToRecycleBin(DockItem item)
    {
        if (item.IsGroup) return;
        string path = item.Path;
        if (!DesktopDeleteGuard.CanDelete(path))
        {
            if (!string.IsNullOrWhiteSpace(path) && (File.Exists(path) || Directory.Exists(path)))
                Warn(L("该条目受保护，不能删除。", "This item is protected and cannot be deleted."));
            else
                Warn(L("找不到要删除的文件或文件夹。", "The file or folder was not found."));
            LogService.Warn("拒绝删除受保护或不安全的条目：" + path);
            return;
        }
        bool isDir = Directory.Exists(path);
        string message = isDir
            ? L($"将把文件夹「{item.Name}」及其内部所有内容移到回收站，是否继续？\n\n完整路径：{path}",
                $"Move the folder \"{item.Name}\" and everything inside it to the Recycle Bin?\n\nFull path: {path}")
            : L($"将「{item.Name}」移到回收站？\n\n完整路径：{path}",
                $"Move \"{item.Name}\" to the Recycle Bin?\n\nFull path: {path}");
        var answer = MessageBox.Show(this, message, "TuckDock", MessageBoxButton.OKCancel,
            isDir ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (answer != MessageBoxResult.OK) return;
        // 确认期间文件状态或路径可能被替换，真正执行前再校验一次。
        if (!DesktopDeleteGuard.CanDelete(path))
        {
            Warn(L("该条目受保护，不能删除。", "This item is protected and cannot be deleted."));
            LogService.Warn("执行前二次校验拦截：" + path);
            return;
        }
        bool isDirNow = Directory.Exists(path);
        if (!isDirNow && !File.Exists(path))
        {
            Warn(L("找不到要删除的文件或文件夹。", "The file or folder was not found."));
            return;
        }
        if (isDirNow != isDir)
        {
            Warn(L("文件状态已变化，请重新操作。", "The item changed. Please try again."));
            return;
        }
        try
        {
            if (isDirNow)
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception ex)
        {
            Warn(L($"删除失败：{ex.Message}", $"Delete failed: {ex.Message}"));
            return;
        }
        LogService.Info("已移到回收站 " + path);
        Edit(() =>
        {
            void Strip(List<DockItem> items)
            {
                items.RemoveAll(i => !i.IsGroup && string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
                foreach (var g in items) if (g.Children != null) Strip(g.Children);
            }
            Strip(_items);
            Strip(Catalog);
        }, undoable: false);
    }

    private static string UniqueName(string dir, string baseName, string extension, out string path)
    {
        for (int n = 1; ; n++)
        {
            string name = n == 1 ? baseName : baseName + " (" + n + ")";
            path = Path.Combine(dir, name + extension);
            if (!File.Exists(path) && !Directory.Exists(path)) return name;
        }
    }

    private static byte[] MinimalBmp()
    {
        byte[] bmp = new byte[58];
        bmp[0] = 0x42; bmp[1] = 0x4D;                     // "BM"
        BitConverter.GetBytes(58).CopyTo(bmp, 2);         // 文件大小
        BitConverter.GetBytes(54).CopyTo(bmp, 10);        // 像素数据偏移
        BitConverter.GetBytes(40).CopyTo(bmp, 14);        // 信息头大小
        BitConverter.GetBytes(1).CopyTo(bmp, 18);         // 宽
        BitConverter.GetBytes(1).CopyTo(bmp, 22);         // 高
        BitConverter.GetBytes((short)1).CopyTo(bmp, 26);  // 平面数
        BitConverter.GetBytes((short)24).CopyTo(bmp, 28); // 位深
        BitConverter.GetBytes(4).CopyTo(bmp, 34);         // 图像大小
        bmp[54] = 0xFF; bmp[55] = 0xFF; bmp[56] = 0xFF;   // 白色
        return bmp;
    }

    private static void WriteEmptyDocx(string path)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        void Add(string entry, string text)
        {
            var e = zip.CreateEntry(entry);
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        Add("[Content_Types].xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
            "</Types>");
        Add("_rels/.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
            "</Relationships>");
        Add("word/document.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
            "<w:body><w:p/><w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/></w:sectPr></w:body></w:document>");
    }
}
