using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using TuckDock.Models;

namespace TuckDock.Services;

/// <summary>打开 Dock 条目的统一入口（Dock 与文件夹网格共用）。</summary>
public static class ItemLauncher
{
    /// <summary>通过系统关联打开指定条目。</summary>
    /// <param name="item">要打开的应用、文件或目录。</param>
    public static void Open(DockItem item) => TryOpen(item, null);

    internal static bool TryOpen(DockItem item, Action? failed)
    {
        try
        {
            item.RefreshAvailability();
            if (item.IsMissing || string.IsNullOrWhiteSpace(item.Path))
                throw new FileNotFoundException("目标暂时不可用，请检查文件或快捷方式。");

            string file = item.Path;
            string arguments = "";
            string verb = item.IsFolder ? "open" : "";
            if (item.Path is "shell:RecycleBinFolder" or "shell:MyComputerFolder" or "shell:Downloads")
            {
                file = ShortcutExport.Resolve("explorer.exe");
                arguments = item.Path;
                verb = "";
            }

            // 优先委托给桌面外壳 explorer.exe 启动：
            // 1) 新进程的父进程归到 explorer.exe，避免任务管理器把模拟器/游戏等后台子进程折叠进 TuckDock 进程组；
            // 2) 行为与在 Windows 桌面双击图标完全一致；若外壳暂不可用则无缝回退到 Process.Start。
            if (TryOpenViaExplorer(file, arguments, verb))
            {
                LogService.Info($"已请求打开 {item.Name}");
                return true;
            }

            var request = new ProcessStartInfo(file, arguments) { UseShellExecute = true };
            if (verb.Length > 0) request.Verb = verb;
            var process = Process.Start(request);
            if (process != null) WatchStartup(process, item.Name, failed);
            LogService.Info($"已请求打开 {item.Name}");
            return true;
        }
        catch (Exception ex)
        {
            failed?.Invoke();
            LogService.Error($"打开失败 {item.Name}", ex);
            System.Windows.MessageBox.Show($"无法打开 {item.Name}\n{ex.Message}", "TuckDock");
            return false;
        }
    }

    /// <summary>
    /// 通过桌面外壳（explorer.exe）的 IShellDispatch2.ShellExecute 委托启动目标，
    /// 使新启动应用的父进程为 explorer.exe 而非 TuckDock.exe。
    /// </summary>
    internal static bool TryOpenViaExplorer(string file, string arguments, string verb)
    {
        object? shellWindowsObj = null;
        object? desktopObj = null;
        object? shellBrowserObj = null;
        IShellView? shellView = null;
        object? folderViewObj = null;
        object? dispatchObj = null;
        try
        {
            var clsidShellWindows = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
            Type? shellWindowsType = Type.GetTypeFromCLSID(clsidShellWindows);
            if (shellWindowsType == null) return false;
            shellWindowsObj = Activator.CreateInstance(shellWindowsType);
            if (shellWindowsObj is not IShellWindows shellWindows) return false;

            object empty1 = Type.Missing;
            object empty2 = Type.Missing;
            const int SwcDesktop = 8;
            const int SwfoNeedDispatch = 1;
            desktopObj = shellWindows.FindWindowSW(ref empty1, ref empty2, SwcDesktop, out _, SwfoNeedDispatch);
            if (desktopObj is not IServiceProvider serviceProvider) return false;

            Guid sidTopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
            Guid iidShellBrowser = new("000214E2-0000-0000-C000-000000000046");
            if (serviceProvider.QueryService(ref sidTopLevelBrowser, ref iidShellBrowser, out shellBrowserObj) != 0 ||
                shellBrowserObj is not IShellBrowser shellBrowser)
                return false;

            if (shellBrowser.QueryActiveShellView(out shellView) != 0 || shellView == null) return false;

            const uint SvgioBackground = 0;
            Guid iidDispatch = new("00020400-0000-0000-C000-000000000046");
            if (shellView.GetItemObject(SvgioBackground, ref iidDispatch, out folderViewObj) != 0 || folderViewObj == null)
                return false;

            dispatchObj = ((dynamic)folderViewObj).Application;
            if (dispatchObj == null) return false;

            // SW_SHOWNORMAL = 1；目录传空串以保留快捷方式自身配置的起始目录。
            ((dynamic)dispatchObj).ShellExecute(file, arguments, "", verb, 1);
            return true;
        }
        catch (Exception ex)
        {
            LogService.Warn("外壳委托启动不可用，回退直接启动：" + ex.Message);
            return false;
        }
        finally
        {
            ReleaseCom(dispatchObj);
            ReleaseCom(folderViewObj);
            ReleaseCom(shellView);
            ReleaseCom(shellBrowserObj);
            ReleaseCom(desktopObj);
            ReleaseCom(shellWindowsObj);
        }
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj != null && Marshal.IsComObject(obj))
        {
            try { Marshal.ReleaseComObject(obj); }
            catch { /* 忽略 COM 释放异常 */ }
        }
    }

    // 中间启动器可能正常退出，只在非零退出时提前解除等待。
    private static async void WatchStartup(Process process, string name, Action? failed)
    {
        try
        {
            using (process)
            {
                bool exited = await System.Threading.Tasks.Task.Run(() => process.WaitForExit(2500));
                if (!exited || process.ExitCode == 0) return;
                failed?.Invoke();
                if (process.ExitCode != unchecked((int)0xC0000142)) return;
                LogService.Warn($"{name} 启动失败 0xc0000142");
            }
        }
        catch (Exception ex) { LogService.Warn("无法确认启动结果 " + ex.Message); }
    }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object Item([In, MarshalAs(UnmanagedType.Struct)] object index);
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object _NewEnum();
        void Register([In, MarshalAs(UnmanagedType.IDispatch)] object pid, [In] int hwnd, [In] int swClass, out int plCookie);
        void RegisterPending([In] int lThreadId, [In, MarshalAs(UnmanagedType.Struct)] ref object pvarloc, [In, MarshalAs(UnmanagedType.Struct)] ref object pvarlocRoot, [In] int swClass, out int plCookie);
        void Revoke([In] int lCookie);
        void OnNavigate([In] int lCookie, [In, MarshalAs(UnmanagedType.Struct)] ref object pvarLoc);
        void OnActivated([In] int lCookie, [In] bool fActive);
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW([In, MarshalAs(UnmanagedType.Struct)] ref object pvarLoc, [In, MarshalAs(UnmanagedType.Struct)] ref object pvarLocRoot, [In] int swClass, out int phwnd, [In] int swfwOptions);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig]
        int QueryService([In] ref Guid guidService, [In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppvObject);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void _VtblGap1_12();
        [PreserveSig]
        int QueryActiveShellView(out IShellView? ppshv);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        void _VtblGap1_12();
        [PreserveSig]
        int GetItemObject(uint uItem, [In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);
    }
}
