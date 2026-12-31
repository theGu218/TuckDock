using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TuckDock.Models;
using TuckDock.Services;

namespace TuckDock.Tests;

/// <summary>
/// 无 UI 的单元测试运行器。覆盖配置读写的 P0 数据安全行为。
/// </summary>
internal static class TestRunner
{
    private static int _passed;
    private static int _failed;

    private static BitmapSource SampleIcon(int side, int x, int y, int w, int h)
    {
        var pixels = new byte[side * side * 4];
        for (int row = y; row < y + h; row++)
            for (int col = x; col < x + w; col++)
                pixels[(row * side + col) * 4 + 3] = 255;
        return BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
    }

    [STAThread]
    private static int Main()
    {
        Run("Settings_FailedReplaceAndRetry", () => {
            string dir = NewTempDir();
            try {
                var prefs = new AppSettings(dir) { Size = 48 };
                prefs.Save();
                using (var locked = File.Open(prefs.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    prefs.Size = 60;
                    prefs.Save();
                    Assert(Directory.GetFiles(dir).Length == 1, "写入失败应清理临时文件");
                    Assert(File.ReadAllText(prefs.FilePath).Contains("Size=48"), "保留原有设置");
                    Assert(!string.IsNullOrEmpty(prefs.SaveError), "失败应有错误说明");
                }
                prefs.Save();
                var next = new AppSettings(dir);
                next.Load();
                Assert(prefs.SaveError == null && next.Size == 60, "释放占用后重试应写入未保存的设置");
            } finally { Cleanup(dir); }
        });
        Run("Settings_BackupSafeStartup", () => {
            string dir = NewTempDir();
            try {
                var prefs = new AppSettings(dir);
                const string backup = "Language=en-US\nSize=55\nHideTaskbar=1\nRememberVisibility=1";
                File.WriteAllText(prefs.FilePath + ".bak", backup);
                File.WriteAllText(prefs.FilePath, "garbage\nHideDesktop=1\0");
                prefs.Load();
                Assert(prefs.Size == 55 && prefs.Language == "en-US", "主文件受损时从备份读取");
                Assert(!prefs.HideTaskbar && !prefs.HideDesktop, "恢复备份时不应接管系统界面");
                Assert(File.ReadAllText(prefs.FilePath).StartsWith("garbage"), "读取不落盘");
                prefs.Save();
                Assert(File.ReadAllText(prefs.FilePath + ".bak") == backup, "第一次写回保护有效备份");
                var current = new AppSettings(dir);
                current.Load();
                Assert(current.Size == 55 && !current.HideTaskbar, "重试保存后下次启动安全");
            } finally { Cleanup(dir); }
        });
        Run("Settings_MissingInvalidAndTruncated", () => {
            string dir = NewTempDir();
            try {
                var prefs = new AppSettings(dir);
                prefs.Load();
                Assert(!prefs.OfferLayout && !File.Exists(prefs.FilePath), "首次加载不迁移不写入");
                prefs.Size = 57;
                prefs.Save();
                prefs.HideTaskbar = true;
                prefs.Save();
                string data = File.ReadAllText(prefs.FilePath);
                File.WriteAllText(prefs.FilePath, data.Substring(0, data.IndexOf("Status=", StringComparison.Ordinal)));
                var next = new AppSettings(dir);
                next.Load();
                Assert(next.Size == 57 && !next.HideTaskbar, "截断后不应误用部分显隐设置");
                File.WriteAllText(prefs.FilePath + ".bak", "bad");
                File.WriteAllBytes(prefs.FilePath, new byte[] { 0xff, 0xff });
                var fallback = new AppSettings(dir);
                fallback.Load();
                Assert(fallback.SmartHide && !fallback.OfferLayout && !fallback.HideDesktop, "双损坏使用安全默认值");
                File.WriteAllText(prefs.FilePath, "Size=56\nStatus=broken\nAlpha=20");
                var partial = new AppSettings(dir);
                partial.Load();
                Assert(partial.Size == 56 && partial.Status && partial.Alpha == 20, "坏字段应保留默认值，其他字段继续生效");
            } finally { Cleanup(dir); }
        });
        Run("Settings_LockedLoadProtectsOriginal", () => {
            string dir = NewTempDir();
            try {
                var prefs = new AppSettings(dir);
                File.WriteAllText(prefs.FilePath, "Size=64");
                File.WriteAllText(prefs.FilePath + ".bak", "Size=40");
                using (File.Open(prefs.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    prefs.Load();
                Assert(prefs.Size == 40 && prefs.ReadBlocked, "占用期间只读备份");
                prefs.Save();
                Assert(prefs.SaveError != null && File.ReadAllText(prefs.FilePath) == "Size=64", "不得用旧备份覆盖原配置");
                prefs.Size = 59;
                prefs.RetrySave();
                Assert(!prefs.ReadBlocked && prefs.SaveError == null && File.ReadAllText(prefs.FilePath).Contains("Size=59"), "明确重试保存本次修改");
                string[] preserved = Directory.GetFiles(dir, "*.original");
                Assert(preserved.Length == 1 && File.ReadAllText(preserved[0]) == "Size=64" &&
                    File.ReadAllText(prefs.FilePath + ".bak") == "Size=40", "保留原文件和旧备份");
            } finally { Cleanup(dir); }
        });
        Run("Startup_CompareCommand", () => {
            const string exe = @"D:\Apps 新版\TuckDock.exe";
            Assert(AutoStartService.Compare(null, exe) == StartupState.Off, "未配置");
            Assert(AutoStartService.Compare("\"d:\\apps 新版\\TuckDock.exe\"", exe) == StartupState.Current, "忽略大小写");
            Assert(AutoStartService.Compare(@"D:\Old\TuckDock.exe", exe) == StartupState.Different, "旧路径");
            Assert(AutoStartService.Compare(exe + ".old", exe) == StartupState.Different, "不能只比较前缀");
            Assert(AutoStartService.Compare("\"" + exe + "\" --once", exe) == StartupState.Different, "带参数的命令不能冒充标准项");
        });
        Run("Restore_ExplorerUnavailableDuringRestore", () => {
            string dir = NewTempDir();
            try {
                var target = new FakeTarget();
                var ctrl = new VisibilityController(dir, "test.flag", target);
                ctrl.HideAtStartup();
                target.Ready = target.SetResult = false;
                ctrl.RestoreOnExit();
                Assert(File.Exists(Path.Combine(dir, "test.flag")), "暂时失败不能清除标记");
                target.Ready = target.SetResult = target.Visible = true;
                ctrl.SyncToDesired();
                Assert(target.Visible && !File.Exists(Path.Combine(dir, "test.flag")), "用户恢复后不能被旧的校正再次隐藏");
            } finally { Cleanup(dir); }
        });
        Run("Restore_ManualRetryPendingMarker", () => {
            string dir = NewTempDir();
            try {
                string flag = Path.Combine(dir, "test.flag");
                File.WriteAllText(flag, "area=0,0,1920,1040,1920,1080");
                var target = new FakeTarget { Visible = false };
                var ctrl = new VisibilityController(dir, "test.flag", target);
                ctrl.RestoreOnExit();
                Assert(target.Visible && !File.Exists(flag), "手动恢复需要处理尚未认领的旧标记");
            } finally { Cleanup(dir); }
        });
        Run("Restore_ProtectPendingWorkArea", () => {
            string dir = NewTempDir();
            try {
                string flag = Path.Combine(dir, "test.flag");
                File.WriteAllText(flag, "area=0,0,1920,1040,1920,1080");
                var target = new FakeTarget { SetResult = false };
                var ctrl = new VisibilityController(dir, "test.flag", target);
                Assert(!ctrl.SetVisible(false, out _) && File.Exists(flag) && File.ReadAllText(flag).StartsWith("area="),
                    "旧工作区没恢复前不可覆盖其恢复记录");
            } finally { Cleanup(dir); }
        });
        Run("Settings_CorrectedRangeSuspendsHide", () => {
            string dir = NewTempDir();
            try {
                var prefs = new AppSettings(dir);
                File.WriteAllText(prefs.FilePath, "Size=-1\nRememberVisibility=1\nHideTaskbar=1");
                prefs.Load();
                Assert(prefs.Size == 36 && !prefs.HideTaskbar && prefs.Recovery == AppSettings.RecoveryKind.Partial,
                    "越界字段保留纠正值，本次不接管任务栏");
            } finally { Cleanup(dir); }
        });
        Run("Restore_ExplicitShowFailedDuringExplorerRestart", () => {
            string dir = NewTempDir();
            try {
                var target = new FakeTarget();
                var ctrl = new VisibilityController(dir, "test.flag", target);
                ctrl.HideAtStartup();
                target.Ready = target.SetResult = false;
                Assert(!ctrl.SetVisible(true, out _) && ctrl.DesiredVisible, "显示失败后仍应以用户要求的显示为目标");
                target.Ready = target.SetResult = true;
                ctrl.SyncToDesired();
                Assert(target.Visible && ctrl.DesiredVisible, "Explorer 就绪后补试显示");
            } finally { Cleanup(dir); }
        });
        Run("Catalog_LegacyAndHistory", () => {
            string dir = NewTempDir();
            try {
                var config = new DockConfigService(dir);
                const string old = "[g] 学习\n    环境一\tA.lnk\n    环境二\tB.lnk";
                File.WriteAllText(config.FilePath, old);
                var pins = config.Load();
                var apps = config.Catalog;
                Assert(apps.Count == 1 && apps[0].Children!.Count == 2, "沿用旧文件夹和两个不同的快捷方式");
                Assert(File.ReadAllText(config.FilePath) == old, "只读升级不重写配置");
                pins.Clear();
                for (int i = 0; i < 40; i++) pins.Add(new DockItem { Name = "应用" + i, Path = i + ".exe" });
                config.IncludeNewPins(new(), pins);
                var store = new ShortcutStore(dir, dir);
                while (pins.Count > 0) DockTree.Unpin(pins, pins[0], config.Recent, store, new());
                Assert(config.Recent.Count == 30, "最近记录仍有限制");
                config.Recent.Clear();
                config.Save(pins);
                var next = new DockConfigService(dir);
                Assert(next.Load().Count == 0 && next.Recent.Count == 0, "空主栏保持为空");
                Assert(next.Catalog.Count == 41 && next.Catalog.ContainsPath("0.exe"), "第一个入口仍在完整清单中");
            } finally { Cleanup(dir); }
        });
        Run("Catalog_RemoveAndTrackMoves", () => {
            string dir = NewTempDir();
            try {
                var config = new DockConfigService(dir);
                File.WriteAllText(config.FilePath, "工具\tOld.lnk");
                var pins = config.Load();
                AppCatalog.Relocate(config.Catalog, "OLD.LNK", "Restored.lnk");
                Assert(pins[0].Path == "Old.lnk" && config.Catalog.ContainsPath("Restored.lnk"), "路径随还原更新，不共用布局对象");
                config.Catalog.Clear();
                config.IncludeNewPins(pins, pins);
                config.Save(pins);
                var next = new DockConfigService(dir);
                Assert(next.Load().Count == 1 && next.Catalog.Count == 0, "仅移出清单，重启不再填回");
            } finally { Cleanup(dir); }
        });
        Run("Catalog_SearchAndPin", () => {
            var a = new DockItem { Name = "Lab Alpha", Path = "a.lnk" };
            var b = new DockItem { Name = "Lab Beta", Path = "b.lnk" };
            var group = new DockItem { Name = "课程", Children = new() { a, b } };
            var apps = new List<DockItem> { group };
            Assert(AppCatalog.Search(apps, "  BETA ")[0] == b, "跨分组按名称检索");
            var pins = new List<DockItem> { new() { Path = "A.lnk" } };
            var copy = AppCatalog.ForPin(group, pins, path => path);
            Assert(copy?.Children?.Count == 1 && copy.Children[0].Path == b.Path, "组内仅复制未固定项");
            pins.Add(copy!);
            Assert(AppCatalog.ForPin(b, pins, path => path) == null && group.Children!.Count == 2, "深层去重且保留原组");
        });
        Run("Catalog_ExistingFolderAndAppsOnly", () => {
            var pins = new List<DockItem> { new() { Name = "研发", Children = new() {
                new() { Name = "编辑器", Path = "edit.exe" }
            } } };
            var apps = new List<DockItem>();
            AppCatalog.Include(apps, pins);
            var before = DockTree.Snapshot(pins);
            pins[0].Children!.Add(new DockItem { Name = "测试", Path = "test.lnk" });
            pins.Add(new DockItem { Name = "测试文档", Path = @"D:\report.docx" });
            AppCatalog.Include(apps, pins, before);
            Assert(apps.Count == 1 && apps[0].Children!.Count == 2, "同名已有组内新增，文档不自动导入");
            Assert(AppCatalog.Search(apps, "测试").Count == 1, "仅搜索应用");
        });
        Run("Catalog_RepairOnlyDamagedSection", () => {
            string dir = NewTempDir();
            try {
                var config = new DockConfigService(dir);
                File.WriteAllText(config.FilePath, "原主栏\ta.exe");
                var pins = config.Load();
                config.Catalog.Add(new DockItem { Name = "未固定", Path = "extra.lnk" });
                config.Save(pins);
                pins[0].Name = "最新主栏";
                config.Save(pins);
                string backup = File.ReadAllText(config.BackupPath);
                File.WriteAllText(config.FilePath, "最新主栏\ta.exe\n[apps-v1] %%%");
                var restored = config.Load();
                Assert(restored[0].Name == "最新主栏" && config.Catalog.ContainsPath("extra.lnk"), "仅从备份恢复损坏的清单");
                config.Save(restored);
                Assert(File.ReadAllText(config.BackupPath) == backup, "首次重存保留完好备份");
            } finally { Cleanup(dir); }
        });
        Run("Catalog_OptInPrograms", () => {
            string dir = NewTempDir();
            try {
                var folder = Directory.CreateDirectory(Path.Combine(dir, "工具"));
                File.WriteAllText(Path.Combine(folder.FullName, "样例.lnk"), "shortcut");
                File.WriteAllText(Path.Combine(dir, "说明.txt"), "readme");
                var found = ProgramShortcuts.Scan(new[] { dir, dir, Path.Combine(dir, "missing") });
                Assert(found.Count == 1 && found[0].Name == "样例" && found[0].Path.EndsWith(".lnk"), "只导入应用入口，忽略不可访问目录和重复项");
            } finally { Cleanup(dir); }
        });
        Run("Dock_ExactAndOverflow", () => {
            var full = DockLayout.Fit(168, 36, 36, 8, 1, 2, 1);
            Assert(full.Pins == 2 && full.Running == 1 && full.Gap == 8 && !full.More, "四格原间距刚好放满");
            var gapTight = DockLayout.Fit(160, 36, 36, 8, 1, 2, 1);
            Assert(gapTight.Size == 36 && gapTight.Gap == 5 && !gapTight.More, "D2：先缩间距保住原图标尺寸");
            var extra = DockLayout.Fit(168, 36, 36, 4, 1, 2, 2);
            Assert(extra.Pins == 2 && extra.Running == 0 && extra.More, "最小间距与最小尺寸仍放不下时进入溢出");
        });
        Run("Dock_ShrinkAndRestore", () => {
            var gapFirst = DockLayout.Fit(190, 44, 36, 8, 1, 2, 1);
            Assert(gapFirst.Size == 44 && gapFirst.Gap == 4 && !gapFirst.More, "D2：优先缩间距，尽量不缩图标");
            var shrinkIcon = DockLayout.Fit(172, 44, 36, 8, 1, 2, 1);
            Assert(shrinkIcon.Size == 40 && shrinkIcon.Gap == 4 && !shrinkIcon.More, "D2：间距到底后再按比例缩图标");
            var many = DockLayout.Fit(332, 68, 36, 8, 1, 500, 30);
            Assert(many.Size == 36 && many.Gap == 4 && many.More, "D2：不再限制最多缩 8，收敛到最小尺寸再溢出");
            var wide = DockLayout.Fit(600, 44, 36, 8, 1, 2, 1);
            Assert(wide.Size == 44 && wide.Gap == 8 && !wide.More, "变宽恢复用户尺寸与间距");
            var tiny = DockLayout.Fit(80, 40, 36, 8, 4, 2, 5);
            Assert(tiny.Pins == 0 && tiny.Running == 0 && tiny.More, "极窄时仍保留更多");
        });
        Run("Dock_LeftShiftAvoidsStatus", () => {
            Assert(DockLayout.AnchorLeft(1600, 600, 260) == 500, "空间够时绝对居中");
            Assert(DockLayout.AnchorLeft(1600, 1100, 260) == 240, "挤到状态区时向左让位贴近状态区左边");
            Assert(DockLayout.AnchorLeft(1600, 1400, 260, 12) == 12, "左边距兜底不越出屏幕左侧");
        });
        Run("Dock_OverflowPriority_KeepsForegroundFoldersRunningAndRecent", () => {
            var candidates = new[]
            {
                new DockLayout.SlotCandidate(0, isPin: true, isGroup: false, isRunning: false, isForeground: false, lastUsed: 1),
                new DockLayout.SlotCandidate(1, isPin: true, isGroup: true,  isRunning: false, isForeground: false, lastUsed: 0),
                new DockLayout.SlotCandidate(2, isPin: true, isGroup: false, isRunning: false, isForeground: false, lastUsed: 10),
                new DockLayout.SlotCandidate(3, isPin: true, isGroup: false, isRunning: true,  isForeground: false, lastUsed: 0),
                new DockLayout.SlotCandidate(4, isPin: false, isGroup: false, isRunning: true, isForeground: false, lastUsed: 0),
                new DockLayout.SlotCandidate(5, isPin: true, isGroup: false, isRunning: true,  isForeground: true,  lastUsed: 0),
            };
            var kept = DockLayout.PickVisible(candidates, 4);
            Assert(kept.Contains(5), "前台所属应用永不先收");
            Assert(kept.Contains(1), "文件夹永不先收");
            Assert(kept.Contains(4), "未固定运行中应用优先留主栏");
            Assert(kept.Contains(3), "已固定运行中应用优先于未运行固定项");
            Assert(!kept.Contains(0) && !kept.Contains(2), "未运行固定项优先收起");

            var keptFive = DockLayout.PickVisible(candidates, 5);
            Assert(keptFive.Contains(2) && !keptFive.Contains(0), "同为未运行固定项，最久没用的(0)最先收起");
        });
        Run("Dock_NarrowToolStrip", () => {
            var tight = DockLayout.Fit(120, 68, 36, 18, 4, 10, 0);
            Assert(tight.Tools == 2 && tight.More && tight.Pins == 0, "窄屏为更多保留一格，其余工具放入面板");
            var tools = DockLayout.Fit(140, 68, 68, 18, 4, 0, 0);
            Assert(tools.Tools == 1 && tools.More, "只有工具且到最小尺寸时也可收纳");
        });
        Run("Dock_LayoutPreferences", () => {
            string dir = NewTempDir();
            try {
                var prefs = new AppSettings(dir) { AutoOverflow = false, WidthPercent = 65, MinimumSize = 42 };
                prefs.Save();
                var next = new AppSettings(dir);
                next.Load();
                Assert(!next.AutoOverflow && next.WidthPercent == 65 && next.MinimumSize == 42, "重读横向滚动偏好");
            } finally { Cleanup(dir); }
        });
        Run("Windows_RecentAndClosed", () => {
            var recent = new WindowHistory();
            var a = new IntPtr(101);
            var b = new IntPtr(102);
            recent.Visit(a);
            recent.Visit(b);
            Assert(recent.Choose([a, b], IntPtr.Zero) == b, "同名窗口按最近使用选中，包括已最小化的窗口");
            Assert(recent.Choose([a, b], a) == IntPtr.Zero, "已有前台窗口时展开选择");
            Assert(recent.Choose([a, new IntPtr(103)], IntPtr.Zero) == a, "排除已关闭的最近窗口");
        });
        Run("Windows_WheelAndPrivacy", () => {
            var a = new IntPtr(1);
            var b = new IntPtr(2);
            var c = new IntPtr(3);
            Assert(WindowHistory.Step([a, b, c], c, -120) == a, "向下循环到首个窗口");
            Assert(WindowHistory.Step([a, b, c], a, 120) == c, "向上循环到末尾");
            Assert(WindowHistory.Step([a], a, 120) == IntPtr.Zero, "单窗口滚动不最小化");
            string dir = NewTempDir();
            try {
                new AppSettings(dir) { ListOnly = true }.Save();
                var next = new AppSettings(dir);
                next.Load();
                Assert(next.ListOnly, "保留仅列表偏好");
            } finally { Cleanup(dir); }
        });
        Run("Launch_SameTargetAndRetry", () => {
            var gate = new LaunchCoordinator();
            const string app = @"C:\Tools\Editor.exe";
            Assert(gate.Decide(app, 0, false, false) == LaunchAction.Start, "首次启动");
            Assert(gate.Decide(app.ToLowerInvariant(), 600, false, false) == LaunchAction.Wait, "跨入口去重");
            Assert(gate.Decide(app, 900, true, false) == LaunchAction.Activate, "窗口优先");
            Assert(gate.Decide(app, 1020, true, false) == LaunchAction.Wait, "180ms 内硬件防误双击");
            Assert(gate.Decide(app, 1200, true, false) == LaunchAction.Activate, "超过 180ms 再次点击立即响应最小化/切换");
            Assert(gate.Decide("A.url", 0, false, false) == LaunchAction.Start &&
                   gate.Decide("B.url", 5, false, false) == LaunchAction.Start, "不同游戏");
            Assert(gate.Decide("A.url", 400, false, false) == LaunchAction.Wait, "相同入口防连点");
            Assert(gate.Decide("A.url", 850, false, false) == LaunchAction.Start, "文档与协议只短暂去重");
            gate.Failed("A.url", 850);
            Assert(gate.Decide("A.url", 851, false, false) == LaunchAction.Start, "失败后可重试");
        });
        Run("Launch_Preferences", () => {
            string dir = NewTempDir();
            try {
                var p = new AppSettings(dir);
                p.SetLaunchMode(@"C:\应用=1\app.exe", LaunchMode.Reuse);
                p.Save();
                var next = new AppSettings(dir);
                next.Load();
                Assert(next.ModeFor(@"c:\应用=1\APP.EXE") == LaunchMode.Reuse, "按路径保存");
                next.SetLaunchMode(@"c:\应用=1\APP.EXE", LaunchMode.Smart);
                Assert(next.ModeFor(@"C:\应用=1\app.exe") == LaunchMode.Smart, "恢复智能模式");
            } finally { Cleanup(dir); }
        });
        Run("Launch_TrayAndExplicitIntent", () => {
            var gate = new LaunchCoordinator();
            const string app = @"C:\Tools\clash-verge.exe";
            Assert(gate.Decide(app, 0, false, true) == LaunchAction.Tray, "后台单实例");
            Assert(gate.Decide(app, 100, false, true, force:true) == LaunchAction.Start, "手动启动");
            Assert(gate.Decide("slow.exe", 1, false, false) == LaunchAction.Start, "开始");
            Assert(gate.Decide("slow.exe", 3500, false, true) == LaunchAction.Wait, "进程存在，等待窗口");
            Assert(gate.Decide("slow.exe", 8100, false, true) == LaunchAction.Start, "超时解锁");
            Assert(gate.Decide("tray.exe", 0, false, true, LaunchMode.Reuse) == LaunchAction.Tray, "优先复用");
            Assert(gate.Decide("new.exe", 0, true, true, LaunchMode.Always) == LaunchAction.Start, "始终请求启动");
        });
        Run("Folder_OutsidePressAndRelease", () => {
            var folder = new IntPtr(1);
            var dock = new IntPtr(2);
            var outside = new IntPtr(3);
            var click = new FolderClick(folder, dock);
            var preview = new IntPtr(4);
            Assert(!click.ShouldClose(preview, 1, preview) && !click.ShouldClose(preview, 2, preview), "预览翻页保护父窗口");
            foreach (var target in new[] { IntPtr.Zero, folder, dock })
            {
                Assert(!click.ShouldClose(target, 1) && !click.ShouldClose(outside, 2), "点击源受保护");
                Assert(!click.ShouldClose(outside, 1) && !click.ShouldClose(target, 2), "允许拖入");
            }
            Assert(!click.ShouldClose(outside, 1) && click.ShouldClose(outside, 2), "左键在外部松开");
            Assert(!click.ShouldClose(outside, 4) && !click.ShouldClose(outside, 2) &&
                click.ShouldClose(outside, 8), "右键配对");
            Assert(!click.ShouldClose(outside, 8), "不重复收起");
        });
        Run("Hover_MicroMovementAndEdges", () => {
            Assert(!HoverProfile.Moved(1.5,0) && HoverProfile.Moved(1.51,0), "微动阈值");
            Assert(HoverProfile.Moved(1.2,1.2), "二维累计位移");
            Assert(!HoverProfile.InLane(-1,4,120,40,26,false), "首次进入要在栏内");
            Assert(HoverProfile.InLane(-1,4,120,40,26,true) && HoverProfile.InLane(121,4,120,40,26,true), "两端容错");
            Assert(!HoverProfile.InLane(123,4,120,40,26,true) && !HoverProfile.InLane(80,-27,120,40,26,true), "真正离开");
        });
        Run("Hover_SingleNearestEdge", () => {
            Assert(HoverProfile.Weight(.5,0,35)==1 && HoverProfile.Weight(.75,0,35)==1, "最近图标覆盖间隙和边缘");
            Assert(HoverProfile.Weight(.751,0,35)==0, "边界外不触发");
        });
        Run("Hover_ContinuousGapAndModes", () => {
            Assert(HoverProfile.Weight(0,1,35)==1 && HoverProfile.Weight(1,0,35)==0, "中心与单图标");
            double near = HoverProfile.Weight(1,1,35);
            double outer = HoverProfile.Weight(2,1,35);
            Assert(near >= .55 && near <= .65 && outer >= .15 && outer <= .25, "柔和联动左右两级振幅");
            Assert(HoverProfile.Weight(1,2,35) > near && HoverProfile.Weight(2,2,35) > outer, "波浪幅度更大");
            Assert(HoverProfile.Weight(.5,1,35) > .55 && Math.Abs(HoverProfile.Weight(.499,1,35) -
                HoverProfile.Weight(.501,1,35)) < .005, "间隙过渡连续");
            Assert(HoverProfile.Weight(3,2,100)==0, "远处图标不动");
        });
        Run("Hover_FalloffAndStrength", () => {
            foreach (int style in new[] { 1, 2 })
            {
                double previous = 1;
                for (int i = 1; i <= 300; i++)
                {
                    double d = i / 100.0, value = HoverProfile.Weight(d, style, 35);
                    Assert(value >= 0 && value <= previous && previous - value < .015, "向外平滑衰减");
                    Assert(HoverProfile.Weight(d,style,0) <= value && value <= HoverProfile.Weight(d,style,100), "强度可调");
                    previous = value;
                }
                Assert(previous == 0, "第三圈静止");
            }
        });
        Run("Hover_SpringReversesAndSettles", () => {
            var a = new HoverSpring();
            var b = new HoverSpring();
            for (int i=0;i<3;i++) a.Advance(1, 1.0/60, 160);
            for (int i=0;i<6;i++) b.Advance(1, 1.0/120, 160);
            Assert(Math.Abs(a.Value - b.Value) < .001, "帧率不改变轨迹");
            double start = a.Value;
            a.Advance(0, .001, 160);
            Assert(start > 0 && start < 1 && a.Value > start, "折返保留速度");
            for (int i=0;i<120;i++) a.Advance(0, 1.0/60, 160);
            Assert(a.Value == 0, "回落后完全静止");
        });
        Run("Hover_ModeSettings", () => {
            string dir = NewTempDir();
            try {
                var p = new AppSettings(dir);
                Assert(p.HoverStyle == 1 && p.Influence == 35, "柔和默认");
                p.HoverStyle=2; p.Influence=85; p.Save();
                var next = new AppSettings(dir); next.Load();
                Assert(next.HoverStyle==2 && next.Influence==85, "保留风格与强度");
                next.ResetMotion();
                Assert(next.HoverStyle==1 && next.Influence==35, "恢复默认");
            } finally { Cleanup(dir); }
        });
        Run("Icons_CenterWithoutStretching", () => {
            var icon = IconNormalizer.Choose(() => SampleIcon(256, 0, 0, 72, 36))!;
            int side = icon.PixelWidth;
            Assert(side == icon.PixelHeight && side >= 72 && side <= 84, "裁去空白，保留全部内容");
            var pixels = new byte[side * side * 4];
            icon.CopyPixels(pixels, side * 4, 0);
            int count = 0;
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    if (pixels[(y * side + x) * 4 + 3] == 0) continue;
                    Assert(Math.Abs(x + .5 - side / 2.0) <= 36 && Math.Abs(y + .5 - side / 2.0) <= 18, "居中");
                    count++;
                }
            Assert(count == 72 * 36, "不丢像素、不拉伸");
        });
        Run("Icons_PreserveIntentionalMargins", () => {
            int calls = 0;
            foreach (var original in new[] { SampleIcon(256, 110, 110, 36, 36), SampleIcon(256, 0, 0, 16, 210),
                SampleIcon(256, 0, 0, 256, 256) })
                Assert(IconNormalizer.Choose(() => original, () => { calls++; return null; }) == original, "保持原图");
            Assert(calls == 0, "正常图标不再请求下一档");
        });
        Run("Icons_SelectByVisibleResolution", () => {
            var tiny = SampleIcon(256, 2, 2, 32, 32);
            var extra = SampleIcon(72, 2, 2, 68, 68);
            Assert(IconNormalizer.Choose(() => tiny, () => extra) == extra, "优先有效分辨率更高的图标");
            var crisp = SampleIcon(256, 0, 0, 96, 96);
            Assert(IconNormalizer.Choose(() => crisp, () => extra)!.PixelWidth >= 96, "保留更清晰的裁剪图");
        });
        Run("Icons_FallbackOnEmptyOrError", () => {
            var large = SampleIcon(32, 0, 0, 32, 32);
            Assert(IconNormalizer.Choose(() => throw new InvalidOperationException(),
                () => SampleIcon(256, 0, 0, 0, 0), () => large) == large, "失败或全透明时继续回退");
            Assert(IconNormalizer.Choose(() => null, () => null) == null, "交给界面显示占位符");
        });
        Run("Timing_PreferencesAndBounds", () => {
            string dir = NewTempDir();
            try {
                var p = new AppSettings(dir);
                Assert(p.IdleMs == 1500 && p.EdgeMs == 150 && p.EdgePixels == 2, "新版时序");
                File.WriteAllText(p.FilePath,"AutoHide=1\nDelay=28\nStatusAutoHide=1");
                p.Load();
                Assert(p.IdleMs == 28000 && p.StatusMode == 1, "保留旧定时");
                p.IdleMs=350; p.EdgeMs=0; p.EdgePixels=9; p.StatusMode=2; p.KeepDesktop=false;
                p.Save();
                var next = new AppSettings(dir); next.Load();
                Assert(next.IdleMs == 350 && next.EdgeMs == 0 && next.EdgePixels == 9 && !next.KeepDesktop && next.StatusMode == 2, "持久化");
                File.WriteAllText(p.FilePath,"IdleMs=-3\nEdgeMs=3000\nEdgePixels=55");
                next.Load();
                Assert(next.IdleMs == 200 && next.EdgeMs == 1000 && next.EdgePixels == 15, "时序边界");
            } finally { Cleanup(dir); }
        });
        Run("Timing_Conditions", () => {
            var p = new AppSettings("unused") { DodgeMaximized=false };
            Assert(!DockAvoidance.Dodge(p,true,true,false,true), "不避让最大化窗口");
            Assert(DockAvoidance.Dodge(p,true,false,true,true), "避让普通窗口");
            Assert(!DockAvoidance.Dodge(p,true,false,false,false), "桌面常驻");
            p.KeepDesktop=false;
            Assert(DockAvoidance.Dodge(p,true,false,false,false), "桌面按时收起");
            Assert(new DockAvoidance().Show(0,false,true,false,false,true,false,200,0), "零延迟唤出");
        });
        Run("Wave_OrderAndDuration", () => {
            var s = new AppSettings("unused");
            var p = new WavePlan(s, 7, 5, true);
            Assert(p.Delay(5) == 0 && p.Delay(4) == p.Delay(6) && p.Delay(0) > p.Delay(1), "从指针向外");
            var reverse = new WavePlan(s, 7, 5, false);
            Assert(reverse.Delay(5) > reverse.Delay(4) && reverse.Delay(0) == 0, "反向收起");
            s.Direction = 0;
            p = new WavePlan(s, 7, 5, true);
            Assert(p.Delay(0) == 0 && p.Delay(6) == 210, "从左到右");
            s.Direction = 1;
            p = new WavePlan(s, 8, 0, true);
            Assert(p.Delay(3)==0 && p.Delay(4)==0 && p.Delay(0)==p.Delay(7), "偶数中心");
            s.Speed = 50;
            Assert(new WavePlan(s,100,0,true).Total <= 800 && new WavePlan(s,100,0,false).Total <= 650, "长栏上限");
            Assert(new WavePlan(s,1,0,true).Delay(0) == 0, "单图标");
        });
        Run("Pins_UnpinRoundTripEmptyAndNested", () => {
            string dir = NewTempDir();
            try {
                var db = new DockConfigService(dir);
                var child = new DockItem { Name="二级", Children = new() { new DockItem {Name="记事本",Path="notepad.exe"} } };
                var pins = new List<DockItem> { new DockItem { Name="AI 工具", Children=new() {child, new DockItem { Name="命令", Path="cmd.exe" } } } };
                var store = new ShortcutStore(dir,dir);
                DockTree.Unpin(pins,pins[0],db.Recent,store,new());
                db.Save(pins);
                var reload = new DockConfigService(dir);
                Assert(reload.Load().Count==0 && reload.Recent.Count==1, "仅余历史不恢复默认项");
                var group=reload.Recent[0];
                Assert(group.Name=="AI 工具" && group.Children![0].Children![0].Name=="记事本" && group.Children[1].Path=="cmd.exe","嵌套顺序");
                DockTree.Repin(pins,reload.Recent,group,group);
                Assert(pins.Count==1 && reload.Recent.Count==0,"恢复后移除记录");
                DockTree.Dissolve(pins,group);
                Assert(pins.Count==2 && pins[0].IsGroup && pins[1].Path=="cmd.exe","只展开一层");
            } finally { Cleanup(dir); }
        });
        Run("Pins_HistoryLimitAndDuplicate", () => {
            var history = new List<DockItem>();
            var pins = new List<DockItem>();
            for(int i=0;i<33;i++){
                var item = new DockItem {Name="item"+i, Path="app"+i+".exe"};
                pins.Add(item);
                DockTree.Unpin(pins,item,history,new ShortcutStore("unused","unused"),new());
            }
            Assert(history.Count==30 && history[0].Name=="item32" && history[29].Name=="item3","上限和顺序");
            pins.Add(new DockItem {Name="alias",Path="APP32.EXE"});
            DockTree.Repin(pins,history,history[0],history[0]);
            Assert(pins.Count==1 && pins[0].Name=="item32" && history.Count==29,"重新固定去重");
        });
        Run("Pins_CollectedGroupReturnsActualPath", () => {
            string dir=NewTempDir();
            try {
                var store = new ShortcutStore(dir,dir);
                string link=Path.Combine(dir,"a.lnk");
                File.WriteAllText(link,"old");
                string stored=store.Collect(link);
                File.WriteAllText(link,"new");
                var group = new DockItem {Name="G",Children=new(){new DockItem{Name="A",Path=stored}}};
                var pins=new List<DockItem>{group};
                var history=new List<DockItem>();
                var journal=new List<(string From,string To)>();
                DockTree.Unpin(pins, group, history, store, journal);
                string returned=history[0].Children![0].Path;
                Assert(returned!=link && File.ReadAllText(link)=="new" && File.ReadAllText(returned)=="old" && journal.Count==1,"不覆盖桌面同名文件");
                Assert(journal[0].To==returned && journal[0].From==stored,"可回退路径");
            } finally { Cleanup(dir); }
        });
        Run("Smart_NewAndLegacy", () => {
            string dir = NewTempDir();
            try {
                var settings = new AppSettings(dir);
                Assert(settings.AutoHide && settings.SmartHide, "默认智能避让");
                File.WriteAllText(settings.FilePath, "AutoHide=1\nDelay=28\nStatusAutoHide=1");
                settings.Load();
                Assert(!settings.SmartHide && settings.StatusAutoHide, "升级保留原始定时模式");
                settings.ChooseLayout(true);
                settings.Save();
                var next = new AppSettings(dir);
                next.Load();
                Assert(next.SmartHide && next.AutoHide && !next.StatusAutoHide && next.Delay == 28, "迁移后保留旧延迟");
            } finally { Cleanup(dir); }
        });
        Run("Dodge_SplitAndFullScreen", () => {
            var dock = new AreaRect(700,1300,1700,1425);
            var status = new AreaRect(2150,1320,2540,1425);
            var split = new AreaRect(0,0,1280,1440);
            Assert(DockAvoidance.Overlaps(split,dock) && !DockAvoidance.Overlaps(split,status), "左右分屏按区域避让");
            Assert(!DockAvoidance.Overlaps(new AreaRect(0,0,2560,1300),dock), "边界接触不重叠");
            var full = new AreaRect(0,0,2560,1440);
            Assert(!DockAvoidance.FullScreen(full,2560,1440,true,true), "普通最大化可唤出");
            Assert(DockAvoidance.FullScreen(full,2560,1440,false,false), "无边框全屏禁止打扰");
            Assert(!DockAvoidance.FullScreen(split,2560,1440,false,false), "分屏允许触底");
        });
        Run("Dodge_DwellAndGrace", () => {
            var d = new DockAvoidance();
            Assert(!d.Show(100,false,true,false,false,true,false,800), "刚触底");
            Assert(!d.Show(230,false,true,false,false,true,false,800), "停留未满");
            Assert(d.Show(250,false,true,false,false,true,false,800), "150ms 唤出");
            Assert(d.Show(950,true,false,true,false,true,false,800), "跨过底部间隙");
            Assert(d.Show(1749,true,false,false,false,true,false,800), "收起前等待");
            Assert(!d.Show(1750,true,false,false,false,true,false,800), "800ms 收起");
            Assert(d.Show(2000,false,false,false,false,false,false,800), "桌面自动展开");
            Assert(!d.Show(2200,true,true,true,false,true,true,800), "全屏禁止弹出");
            Assert(d.Show(2600,true,false,false,true,true,false,800), "菜单或拖动期间保持");
        });
        Run("Visibility_NewLogonHonorsSavedChoiceButCrashPauses", () => {
            string dir = NewTempDir();
            try {
                var time = DateTime.UtcNow.AddMinutes(-5);
                var file = Path.Combine(dir, TaskbarVisibilityController.FlagFileName);
                File.WriteAllText(file, "pid=1");
                File.SetLastWriteTimeUtc(file, time.AddHours(-1));
                Assert(!VisibilityController.PauseAfterCrash(dir, time), "上次登录留下的标记不应阻止重新隐藏");
                Assert(VisibilityController.PauseAfterCrash(dir, null), "时间不确定时先恢复");
                File.WriteAllText(Path.Combine(dir, IconVisibilityController.FlagFileName), "pid=2");
                Assert(VisibilityController.PauseAfterCrash(dir, time), "本次登录有异常则保护恢复入口");
            } finally { Cleanup(dir); }
        });
        Run("Visibility_PendingRecoveryWithoutHide", () => {
            string dir = NewTempDir();
            try {
                var flag = Path.Combine(dir,"test.flag");
                File.WriteAllText(flag,"pid=1");
                var target = new FakeTarget { Visible = false, Ready = false, SetResult = false };
                VisibilityController.RecoverStaleState(dir, "test.flag", target);
                var control = new VisibilityController(dir, "test.flag", target);
                control.CancelStartupHide();
                control.SyncToDesired();
                Assert(File.Exists(flag), "未就绪保留记录");
                target.Ready = target.SetResult = true;
                control.SyncToDesired();
                Assert(target.Visible && !File.Exists(flag), "异常恢复也要等待 Explorer 再补试");
                target.Visible = false;
                control.SyncToDesired();
                Assert(!target.Visible, "恢复完成不接管后续用户操作");
            } finally { Cleanup(dir); }
        });
        Run("Visibility_StartupWaitsForExplorerThenRestores", () => {
            string dir = NewTempDir();
            try {
                var target = new FakeTarget { Ready = false };
                var control = new VisibilityController(dir, "test.flag", target);
                control.HideAtStartup();
                target.Ready = true;
                target.Visible = false;
                control.SyncToDesired();
                Assert(target.SetCalls == 0, "不接管尚未显示的窗口");
                target.Visible = true;
                control.SyncToDesired();
                Assert(!target.Visible && !control.DesiredVisible, "等待 Explorer 就绪后隐藏");
                target.Visible = true;
                control.SyncToDesired();
                Assert(!target.Visible, "登录期间重绘后重新隐藏");
                control.RestoreOnExit();
                Assert(target.Visible && !File.Exists(Path.Combine(dir, "test.flag")), "退出恢复并清理标记");
            } finally { Cleanup(dir); }
        });
        void CheckCancelledStartup(Action<VisibilityController, FakeTarget> cancel)
        {
            string dir = NewTempDir();
            try {
                var target = new FakeTarget { SetResult = false };
                var control = new VisibilityController(dir, "test.flag", target);
                control.HideAtStartup();
                cancel(control, target);
                target.SetResult = true;
                control.SyncToDesired();
                Assert(target.Visible, "取消或超时后不能再隐藏");
            } finally { Cleanup(dir); }
        }
        Run("Visibility_StartupTimeout", () => CheckCancelledStartup((control, _) => {
            for (int i = 0; i < 30; i++) control.SyncToDesired();
        }));
        Run("Visibility_StartupUserShow", () => CheckCancelledStartup((control, target) => {
            target.SetResult = true;
            control.SetVisible(true, out _);
        }));
        Run("Visibility_StartupExit", () => CheckCancelledStartup((control, _) => control.RestoreOnExit()));
        Run("Visibility_FailedRestoreDoesNotRehide", () => {
            string dir = NewTempDir();
            try {
                var target = new FakeTarget();
                var ctrl = new VisibilityController(dir,"pending",target);
                ctrl.SetVisible(false, out _);
                // 窗口已显示，但系统尚未确认工作区恢复。
                target.Visible = true;
                target.SetResult = false;
                Assert(!ctrl.SetVisible(true, out _), "恢复失败需要反馈");
                target.SetResult = true;
                ctrl.SyncToDesired();
                Assert(target.Visible && ctrl.DesiredVisible && File.Exists(Path.Combine(dir,"pending")), "不能重新隐藏，重试所需的记录也不能丢");
            } finally { Cleanup(dir); }
        });
        Run("WorkArea_RestoreOnlyOurOwnChange", () => {
            var screen = new AreaRect(0,0,2560,1440);
            var saved = "area=0,0,2560,1368,2560,1440";
            Assert(TaskbarWorkArea.TryRestoreRect(saved, screen, screen, out var original) && original.Bottom == 1368, "恢复任务栏留白");
            Assert(!TaskbarWorkArea.TryRestoreRect(saved, new AreaRect(0,20,2560,1440),screen,out _), "覆盖了用户的最新更改");
            Assert(!TaskbarWorkArea.TryRestoreRect(saved, screen, new AreaRect(0,0,1920,1080),out _), "分辨率变化");
            Assert(!TaskbarWorkArea.TryRestoreRect("area=0,0,broken", screen, screen,out _), "错误坐标");
        });
        Run("WorkArea_OnlyBottomTray", () => {
            var screen = new AreaRect(0, 0, 2560, 1440);
            var work = new AreaRect(35, 24, 2560, 1368);
            var bar = new AreaRect(0, 1368, 2560, 1440);
            Assert(TaskbarWorkArea.TryExpand(work, bar, screen, out var expanded), "匹配任务栏时应释放");
            Assert(expanded.Equals(new AreaRect(35, 24, 2560, 1440)), "保留左侧和顶部工具栏");
            Assert(!TaskbarWorkArea.TryExpand(screen, bar, screen, out _), "已经全高时保持原状");
            Assert(!TaskbarWorkArea.TryExpand(work, new AreaRect(0, 1438, 2560, 1510), screen, out _), "不修改系统自动隐藏状态");
            Assert(!TaskbarWorkArea.TryExpand(work, new AreaRect(0, 1400, 2560, 1440), screen, out _), "不占用其他工具栏");
            Assert(!TaskbarWorkArea.TryExpand(work, bar, new AreaRect(0,0,1920,1080), out _), "屏幕变更时拒绝旧坐标");
        });
        Run("VisibilityPreferences_DisableClearsBoth", () => {
            var cfg = new AppSettings("unused");
            Assert(cfg.RememberVisibility && !cfg.HideDesktop && !cfg.HideTaskbar, "首次启动应保留原状");
            cfg.SetRememberVisibility(true, false, true);
            Assert(cfg.HideTaskbar && !cfg.HideDesktop, "只记忆任务栏");
            cfg.SetRememberVisibility(false, true, true);
            Assert(!cfg.HideTaskbar && !cfg.HideDesktop && !cfg.RememberVisibility, "禁用时不应留旧偏好");
        });
        Run("VisibilityPreferences_RoundTrip", () => {
            string dir = NewTempDir();
            try {
                var cfg = new AppSettings(dir);
                File.WriteAllText(cfg.FilePath, "HideDesktop=1\nHideTaskbar=1\nRememberVisibility=1\n");
                cfg.Load();
                cfg.Save();
                string text = File.ReadAllText(cfg.FilePath);
                Assert(text.Contains("HideDesktop=1") && text.Contains("HideTaskbar=1") && text.Contains("RememberVisibility=1"), "重启丢失显隐偏好");
            } finally { Cleanup(dir); }
        });
        Run("VisibilityButtons_DefaultsAndRoundTrip", () => {
            string dir = NewTempDir();
            try {
                var prefs = new AppSettings(dir);
                Assert(!prefs.ShowDesktopToggle && !prefs.ShowTaskbarToggle, "首次使用应精简主栏");
                File.WriteAllText(prefs.FilePath, "AutoHide=1\nShowDesktopToggle=1\nShowTaskbarToggle=1");
                prefs.Load();
                Assert(prefs.ShowDesktopToggle && prefs.ShowTaskbarToggle, "升级保留显式选择");
                prefs.ShowDesktopToggle = false;
                prefs.Save();
                var saved = new AppSettings(dir);
                saved.Load();
                Assert(!saved.ShowDesktopToggle && saved.ShowTaskbarToggle && saved.OfferLayout, "两个按钮应可独立设置");
                saved.ChooseLayout(false);
                Assert(saved.ShowTaskbarToggle && !saved.OfferLayout, "保留旧版选择");
                saved.HideTaskbar = true;
                saved.ChooseLayout(true);
                saved.Save();
                prefs.Load();
                Assert(!prefs.OfferLayout && !prefs.ShowTaskbarToggle && prefs.HideTaskbar, "推荐布局只提示一次并保留系统状态");
            } finally { Cleanup(dir); }
        });
        Run("Visibility_ExternalState_NoInterference", () => {
            string dir = NewTempDir();
            try {
                var target = new FakeTarget();
                var controller = new VisibilityController(dir, "hidden", target);
                target.Visible = false;
                controller.SyncToDesired();
                Assert(!controller.DesiredVisible && target.SetCalls == 0, "状态跟随外部更改");
            } finally { Cleanup(dir); }
        });
        Run("Visibility_PreExistingHidden_RemainsHidden", () => {
            string dir = NewTempDir();
            try {
                var target = new FakeTarget { Visible = false };
                var controller = new VisibilityController(dir, "hidden", target);
                Assert(!controller.DesiredVisible, "应读取真实初始状态");
                controller.SyncToDesired();
                controller.RestoreOnExit();
                Assert(target.SetCalls == 0, "不能恢复别人隐藏的窗口");
            } finally { Cleanup(dir); }
        });
        Run("Visibility_MarkerFailure_RefusesHide", () => {
            string dir = NewTempDir();
            try {
                var target = new FakeTarget();
                var controller = new VisibilityController(dir, "missing/sub.flag", target);
                File.WriteAllText(Path.Combine(dir, "missing"), "file");
                Assert(!controller.SetVisible(false, out _) && target.Visible, "恢复标记不可写时必须拒绝隐藏");
            } finally { Cleanup(dir); }
        });
        Run("Visibility_UnsuccessfulRecovery_PreservesMarker", () => {
            string dir = NewTempDir();
            try {
                string flag = Path.Combine(dir, "old.flag");
                File.WriteAllText(flag, "pid=123");
                var target = new FakeTarget { Visible = false, SetResult = false };
                VisibilityController.RecoverStaleState(dir, "old.flag", target);
                new VisibilityController(dir, "old.flag", target).RestoreOnExit();
                Assert(File.Exists(flag), "恢复失败不得清理标记");
            } finally { Cleanup(dir); }
        });
        Run("Settings_BoundsAndLegacy", () => {
            string dir = NewTempDir();
            try {
                var prefs = new AppSettings(dir);
                File.WriteAllText(prefs.FilePath, "AutoHide=0\nAlpha=180\nSize=-1\nTint=oops\n");
                prefs.Load();
                Assert(!prefs.AutoHide && !prefs.Collect && prefs.Size == 36 && prefs.Alpha == 100 && prefs.Tint == "#E3EFFF", "兼容或边界错误");
                prefs.Collect = true;
                prefs.Save();
                var restored = new AppSettings(dir);
                restored.Load();
                Assert(restored.Collect && !restored.AutoHide, "设置丢失");
            } finally { Cleanup(dir); }
        });
        Run("Group_MergeMoveOutAndReorder", () => {
            var a = new DockItem { Path = "a" };
            var b = new DockItem { Path = "b" };
            var root = new List<DockItem> { a, b };
            Assert(DockTree.Move(root, a, root, 1, b, "group") && root.Count == 1, "合并失败");
            var group = root[0];
            var before = DockTree.Snapshot(root);
            Assert(!DockTree.Move(root, group, group.Children!, 0, null, ""), "禁止环");
            Assert(DockTree.Move(group.Children!, a, root, 0, null, "") && root[0] == a && group.Children!.Count == 1, "移出丢失");
            Assert(DockTree.Move(root, a, root, 2, null, "") && root[1] == a, "排序错误");
            Assert(before[0].Children!.Count == 2, "撤销快照被污染");
            Assert(DockTree.Move(root, a, root, 0, group, "") && group.Children!.Count == 2, "拖入已有组失败");
        });
        Run("Shortcut_OnlyDesktopLinks_NoOverwrite", () => {
            string dir = NewTempDir();
            try {
                var store = new ShortcutStore(dir, dir);
                foreach (string name in new[] { "app.exe", "doc.docx", "report.pdf", "sub.url.txt" }) {
                    string file = Path.Combine(dir, name);
                    File.WriteAllText(file, "keep");
                    Assert(store.Collect(file) == file && File.Exists(file), "误移动");
                }
                foreach (string ext in new[] { ".lnk", ".URL" }) {
                    string file = Path.Combine(dir, "app" + ext);
                    File.WriteAllText(file, "first");
                    string saved = store.Collect(file);
                    Assert(!File.Exists(file) && store.Stored(saved), "收纳失败");
                    Assert(store.Collect(saved) == saved, "重复收纳");
                    File.WriteAllText(file, "second");
                    string restored = store.Restore(saved);
                    Assert(restored != file && File.ReadAllText(restored) == "first" && File.ReadAllText(file) == "second", "同名覆盖");
                }
            } finally { Cleanup(dir); }
        });
        Run("GroupPrefix_FileRoundTrip", () => {
            string dir = NewTempDir();
            try {
                var config = new DockConfigService(dir);
                config.Save(new[] { new DockItem { Name = "[g] sample", Path = "a.exe" } });
                Assert(config.Load().ContainsPath("a.exe"), "以 [g] 开头的文件丢失");
            } finally { Cleanup(dir); }
        });
        Run("DockItem_IsFolder_TrueForDirectory", IsFolderTrueForDirectory);
        Run("DockItem_IsFolder_FalseForFile", IsFolderFalseForFile);
        Run("DockItem_CommandName_NotMarkedMissing", CommandNameNotMissing);
        Run("DockItem_CommandName_IsNotPathLike", CommandNameIsNotPathLike);
        Run("DockItem_AbsolutePath_IsPathLike", AbsolutePathIsPathLike);
        Run("DockItem_ContainsPath_DetectsDuplicate", ContainsPathDetectsDuplicate);
        Run("DockItem_ContainsPath_IgnoresCase", ContainsPathIgnoresCase);
        Run("DockItem_ContainsPath_FalseForNew", ContainsPathFalseForNew);
        Run("P0-1 DockItem_MissingPath_KeptButFlagged", MissingPathKeptButFlagged);
        Run("P0-2 DockConfig_EmptyList_StaysEmpty", EmptyListStaysEmpty);
        Run("DockConfig_NoFile_ReturnsDefaults", NoFileReturnsDefaults);
        Run("P0-5 DockConfig_ReSave_CreatesBackup", ReSaveCreatesBackup);
        Run("P0-5 DockConfig_CorruptFile_FallsBackToBackup", CorruptFileFallsBack);
        Run("P0-5 DockConfig_Save_LeavesNoTempFile", SaveLeavesNoTempFile);
        Run("IconController_UsesInitialVisibility", IconControllerInitialVisibility);
        Run("IconController_RecoverStale_WithoutFlag_NoOp", RecoverStaleWithoutFlagIsNoOp);
        Run("c7 DockConfig_NestedGroups_Parse", NestedGroupsParse);
        Run("c7 DockConfig_NestedGroups_RoundTrip", NestedGroupsRoundTrip);
        Run("c8 Search_IsOfficeFile_TrueForOffice", SearchIsOfficeFileTrue);
        Run("c8 Search_IsOfficeFile_FalseForOther", SearchIsOfficeFileFalseForOther);
        Run("c8 Search_Matches_IgnoresCase", SearchMatchesIgnoresCase);
        Run("c11 TaskbarController_UsesInitialVisibility", TaskbarControllerInitialVisibility);
        Run("c11 TaskbarController_RecoverStale_WithoutFlag_NoOp", TaskbarRecoverStaleWithoutFlagIsNoOp);
        Run("c11 VisibilityController_SetVisible_Hidden_WritesFlag", CoreHiddenWritesFlag);
        Run("c11 VisibilityController_SetVisible_Visible_ClearsFlag", CoreVisibleClearsFlag);
        Run("c11 VisibilityController_RecoverStale_WithFlag_Restores", CoreRecoverStaleRestores);
        Run("c11 VisibilityController_Sync_RehidesWhenExternalRestored", CoreSyncRehides);
        Run("p8 Resolver_SplitIconLocation_Variants", ResolverSplitIconLocation);
        Run("p8 Resolver_ReadUrl_Encodings", ResolverReadUrlEncodings);
        Run("p8 Resolver_SteamCandidates_Order", ResolverSteamCandidates);
        Run("p8 Resolver_Collect_RewritesRelativeIcon", ResolverCollectRewritesRelativeIcon);
        Run("p8 Icon_UrlExplicitIcon_Loads", IconUrlExplicitIcon);
        Run("p8 Icon_LnkBrokenIcon_FallsBackToTarget", IconLnkBrokenIconFallsBackToTarget);
        Run("p8 Icon_LnkAllMissing_IsNull", IconLnkAllMissingIsNull);
        Run("p8 Icon_GenericUnknown_IsNull", IconGenericUnknownIsNull);
        Run("p8 Import_Classify_Rules", ImportClassifyRules);
        Run("p8 Import_Scan_Metadata", ImportScanMetadata);
        Run("p8 Import_DedupeByTarget", ImportDedupeByTarget);
        Run("p9 Catalog_SmartDedupe_PrefersPrimaryAndHostArgs", CatalogSmartDedupePrefersPrimaryAndHostArgs);
        Run("p9 Catalog_SmartCategories_GroupsCleanly", CatalogSmartCategoriesGroupsCleanly);
        Run("p9 Catalog_UnifiedSearch_DedupAndOrder", CatalogUnifiedSearchDedupAndOrder);
        Run("p9 Catalog_FilterBeatsKnownAndSuitePrimary", CatalogFilterBeatsKnownAndSuitePrimary);
        Run("p9 Catalog_SearchDedupesByTargetUrl", CatalogSearchDedupesByTargetUrl);
        Run("p8 Import_RemoveEntries_KeepsGroups", ImportRemoveEntriesKeepsGroups);
        Run("p8 Import_DockFile_FormatUnchanged", ImportDockFileFormatUnchanged);
        Run("p9 VersionCompare_Order", VersionCompareOrder);
        Run("p9 UpdateChecker_ChannelAndDowngrade", UpdateCheckerChannelAndDowngrade);
        Run("p10 Avoidance_EdgeRevealUnderDodge", AvoidanceEdgeRevealUnderDodge);
        Run("p10 Avoidance_FullScreenSuppress", AvoidanceFullScreenSuppress);
        Run("p10 Avoidance_IndependentControllers", AvoidanceIndependentControllers);
        Run("p10 Search_ScanDepthAndTruncation", SearchScanDepthAndTruncation);
        Run("p9 NativeTray_PrepareAndReuseBeforeHide", NativeTrayPrepareAndReuseBeforeHide);
        Run("p9 Avoidance_CustomTitleBarFullScreen", AvoidanceCustomTitleBarFullScreen);
        Run("p9 Avoidance_FastWithWindows_SlowOnDesktop", AvoidanceFastWithWindowsSlowOnDesktop);
        Run("p9 Settings_Presets_MatchAndPreserveCustom", SettingsPresetsMatchAndPreserveCustom);
        Run("p9 Shortcut_BenignSourceArgs_ResolvesToExe", ShortcutBenignSourceArgsResolvesToExe);
        Run("v1.0.1 Startup_IntegrityPolicy", StartupIntegrityPolicy);
        Run("v1.1.0 Update_InstallKindAndAssets", UpdateInstallKindAndAssets);
        Run("v1.1.0 Update_Sha256SumsAndNotes", UpdateSha256SumsAndNotes);
        Run("v1.1.0 Update_PortableScriptEndToEnd", UpdatePortableScriptEndToEnd);
        Run("p10 DeleteGuard_DesktopDirectChildOnly", DeleteGuardDesktopDirectChildOnly);
        Run("p10 DeleteGuard_ProtectedPaths", DeleteGuardProtectedPaths);
        Run("p10 CollectedShortcutMap_RoundTrip", CollectedShortcutMapRoundTrip);
        Run("p10 WatchDesktop_SettingsRoundTrip", WatchDesktopSettingsRoundTrip);
        Run("v1.2.0 ArchiveGuard_ProtectsInstalledExeAndProtectedDirs", ArchiveGuardProtectsInstalledExeAndProtectedDirs);
        Run("v1.2.1 WorkArea_MaintainHiddenAndDedupFlag", WorkAreaMaintainHiddenAndDedupFlag);
        Run("v1.2.2 DesktopIcons_NativeToggleGuard", DesktopIconsNativeToggleGuard);
        Run("v1.3.0 Shortcut_AumidAndAppKey", ShortcutAumidAndAppKey);
        Run("v1.3.0 AppWindow_SameInstallTreeAndMatching", AppWindowSameInstallTreeAndMatching);
        Run("v1.3.0 Backdrop_OptInAndWindowOverlap", BackdropOptInAndWindowOverlap);
        Run("v1.3.0 Avoidance_IgnoresClickThroughOverlays", AvoidanceIgnoresClickThroughOverlays);
        Run("v1.3.1 Catalog_SearchHidesMissingDuplicateAndDemotesMissing", CatalogSearchHidesMissingDuplicateAndDemotesMissing);
        Run("v1.3.1 DragDrop_RelocateFromFolderToRoot", DragDropRelocateFromFolderToRoot);
        Run("v1.4.0 WindowSync_EventFilterAndStrategy1", WindowSyncEventFilterAndStrategy1);
        Run("v1.4.0 DockTransition_SlotWidthAndCurves", DockTransitionSlotWidthAndCurves);
        Run("v1.4.1 RunningOrder_StableAppendAndReopen", RunningOrderStableAppendAndReopen);
        Run("v1.4.3 VersionedLauncher_SameNameMatching", VersionedLauncherSameNameMatching);
        Run("v1.4.3 FlashTracker_MarkMatchAndClear", FlashTrackerMarkMatchAndClear);
        Run("v1.4.3 MessageAlert_SettingsAndPolicy", MessageAlertSettingsAndPolicy);
        Run("v1.5.0 MultiWindow_RestoreMaximizeAndBatch", MultiWindowRestoreMaximizeAndBatch);
        Run("v1.5.0 DockDrag_SlotMathAndReorder", DockDragSlotMathAndReorder);
        Run("v1.5.0 AccentMath_ReadableLiftAndLightPass", AccentMathReadableLiftAndLightPass);
        Run("v1.5.0 AccentMath_HexRgbAndLuminance", AccentMathHexRgbAndLuminance);

        Console.WriteLine();
        Console.WriteLine($"PASSED: {_passed}  FAILED: {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static void AccentMathReadableLiftAndLightPass()
    {
        const string dark = "#213047";
        string lifted = AccentMath.ReadableAccent(dark);
        Assert(lifted != dark, "深色强调色应提亮");
        Assert(AccentMath.Luminance(lifted) >= 120, "提亮后应达到可读亮度");
        Assert(AccentMath.ReadableAccent("#E3EFFF") == "#E3EFFF", "浅色强调色原样保留");
        Assert(AccentMath.ReadableAccent("#A5E9DD") == "#A5E9DD", "浅绿强调色原样保留");
    }

    private static void AccentMathHexRgbAndLuminance()
    {
        var (r, g, b) = AccentMath.HexRgb("#FF8000");
        Assert(r == 255 && g == 128 && b == 0, "hex 解析正确");
        Assert(Math.Abs(AccentMath.Luminance("#FFFFFF") - 255) < 0.01, "白色亮度 255");
        Assert(Math.Abs(AccentMath.Luminance("#000000")) < 0.01, "黑色亮度 0");
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine("PASS  " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("FAIL  " + name + " -> " + ex.Message);
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    /// <summary>c8：只有 docx/xlsx/pptx 才算 Office 文件。</summary>
    private static void SearchIsOfficeFileTrue()
    {
        Assert(DesktopSearchService.IsOfficeFile(@"C:\a\报告.docx"), "docx 应被识别");
        Assert(DesktopSearchService.IsOfficeFile(@"C:\a\表.XLSX"), "xlsx 应被识别（忽略大小写）");
        Assert(DesktopSearchService.IsOfficeFile(@"C:\a\演示.pptx"), "pptx 应被识别");
    }

    private static void SearchIsOfficeFileFalseForOther()
    {
        Assert(!DesktopSearchService.IsOfficeFile(@"C:\a\说明.txt"), "txt 不应被识别");
        Assert(!DesktopSearchService.IsOfficeFile(@"C:\a\旧版.doc"), "doc 不在范围内");
        Assert(!DesktopSearchService.IsOfficeFile(string.Empty), "空路径不应被识别");
    }

    private static void SearchMatchesIgnoresCase()
    {
        Assert(DesktopSearchService.Matches(@"C:\a\年度报告.docx", "报告"), "中文关键字应匹配");
        Assert(DesktopSearchService.Matches(@"C:\a\Report.docx", "report"), "英文应忽略大小写");
        Assert(!DesktopSearchService.Matches(@"C:\a\Report.docx", "预算"), "不匹配的关键字应被排除");
        Assert(DesktopSearchService.Matches(@"C:\a\任意.docx", ""), "空关键字应匹配全部");
    }

    /// <summary>嵌套文件夹组：缩进 + [g] 前缀应解析成两层结构。</summary>
    private static void NestedGroupsParse()
    {
        string dir = NewTempDir();
        try
        {
            var service = new DockConfigService(dir);
            File.WriteAllLines(
                service.FilePath,
                new[]
                {
                    "资源管理器\texplorer.exe",
                    "[g] 办公",
                    "    记事本\tnotepad.exe",
                    "    [g] 子组",
                    "        计算器\tcalc.exe",
                },
                Encoding.UTF8);

            List<DockItem> items = service.Load();

            Assert(items.Count == 2, "顶层应有 2 项，实际 " + items.Count);
            Assert(!items[0].IsGroup, "第一项应是普通条目");
            Assert(items[1].IsGroup, "第二项应是文件夹组");
            Assert(items[1].Children!.Count == 2, "组内应有 2 项，实际 " + items[1].Children!.Count);
            Assert(items[1].Children![1].IsGroup, "组内第二项应是子组");
            Assert(items[1].Children![1].Children!.Count == 1, "子组内应有 1 项");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    /// <summary>嵌套结构保存后再读回，层级与条目必须完全一致。</summary>
    private static void NestedGroupsRoundTrip()
    {
        string dir = NewTempDir();
        try
        {
            var service = new DockConfigService(dir);

            var root = new List<DockItem>
            {
                new() { Name = "浏览器", Path = "msedge.exe" },
                new()
                {
                    Name = "工作",
                    Children = new List<DockItem>
                    {
                        new() { Name = "文档", Path = @"C:\docs" },
                        new()
                        {
                            Name = "深层",
                            Children = new List<DockItem>
                            {
                                new() { Name = "计算器", Path = "calc.exe" },
                            },
                        },
                    },
                },
            };

            service.Save(root);
            List<DockItem> loaded = service.Load();

            Assert(loaded.Count == 2, "顶层数量不对");
            Assert(loaded[1].IsGroup, "第二项应仍是组");
            Assert(loaded[1].Children!.Count == 2, "组内数量不对");
            Assert(loaded[1].Children![1].IsGroup, "嵌套子组丢失");
            Assert(loaded[1].Children![1].Children![0].Path == "calc.exe", "深层条目路径不一致");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    /// <summary>启动时尊重已有的可见性，无法读取时默认可见。</summary>
    private static void IconControllerInitialVisibility()
    {
        string dir = NewTempDir();
        try
        {
            bool expected = !DesktopIconService.TryGetVisible(out bool visible) || visible;
            var controller = new IconVisibilityController(dir);
            Assert(controller.DesiredVisible == expected, "桌面初始状态应与系统一致");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    /// <summary>没有残留标记时，启动兜底逻辑不应改动任何东西（不能碰真实桌面）。</summary>
    private static void RecoverStaleWithoutFlagIsNoOp()
    {
        string dir = NewTempDir();
        try
        {
            IconVisibilityController.RecoverStaleState(dir);
            Assert(
                !File.Exists(Path.Combine(dir, "icons-hidden.flag")),
                "无标记时不应产生标记文件");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static string NewTempDir()
    {
        string dir = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "test-tmp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Cleanup(string dir)
    {
        try
        {
            Directory.Delete(dir, true);
        }
        catch
        {
            // 清理失败不影响测试结论。
        }
    }

    // ---------------- DockItem ----------------

    private static void IsFolderTrueForDirectory()
    {
        string dir = NewTempDir();
        try
        {
            var item = new DockItem { Name = "dir", Path = dir };
            item.RefreshAvailability();

            Assert(!item.IsMissing, "directory should not be flagged missing");
            Assert(item.IsFolder, "directory should be detected as folder");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void IsFolderFalseForFile()
    {
        string dir = NewTempDir();
        try
        {
            string file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "x");

            var item = new DockItem { Name = "file", Path = file };
            item.RefreshAvailability();

            Assert(!item.IsMissing, "existing file should not be flagged missing");
            Assert(!item.IsFolder, "file must not be detected as folder");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void CommandNameNotMissing()
    {
        var item = new DockItem { Name = "explorer", Path = "explorer.exe" };
        item.RefreshAvailability();

        Assert(!item.IsMissing, "system command names must not be flagged missing");
        Assert(!item.IsFolder, "command name is not a folder");
    }

    private static void CommandNameIsNotPathLike()
    {
        var item = new DockItem { Name = "explorer", Path = "explorer.exe" };
        Assert(!item.IsPathLike, "bare command name must not be treated as a path");
    }

    private static void AbsolutePathIsPathLike()
    {
        string rooted = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "anything.txt");
        var item = new DockItem { Name = "x", Path = rooted };
        Assert(item.IsPathLike, "rooted path must be treated as a path");
    }

    private static void ContainsPathDetectsDuplicate()
    {
        string dir = NewTempDir();
        try
        {
            string file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "x");

            var items = new List<DockItem>
            {
                new() { Name = "a", Path = file },
            };

            Assert(items.ContainsPath(file), "existing path must be detected as duplicate");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void ContainsPathIgnoresCase()
    {
        string dir = NewTempDir();
        try
        {
            string file = Path.Combine(dir, "Case.txt");
            File.WriteAllText(file, "x");

            var items = new List<DockItem>
            {
                new() { Name = "case", Path = file },
            };

            Assert(
                items.ContainsPath(file.ToUpperInvariant()),
                "duplicate detection must ignore path case");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void ContainsPathFalseForNew()
    {
        string dir = NewTempDir();
        try
        {
            string file = Path.Combine(dir, "new.txt");
            File.WriteAllText(file, "x");

            var items = new List<DockItem>
            {
                new() { Name = "other", Path = Path.Combine(dir, "other.txt") },
            };

            Assert(!items.ContainsPath(file), "new path must not be reported as duplicate");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    // ---------------- P0-1：不丢数据 ----------------

    private static void MissingPathKeptButFlagged()
    {
        string dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "present.txt"), "x");
            string missing = Path.Combine(dir, "gone.txt");

            File.WriteAllLines(
                Path.Combine(dir, "dock.txt"),
                new[]
                {
                    "present\t" + Path.Combine(dir, "present.txt"),
                    "gone\t" + missing,
                });

            var service = new DockConfigService(dir);
            List<DockItem> loaded = service.Load();

            Assert(loaded.Count == 2, $"both entries must be kept, got {loaded.Count}");

            DockItem goneItem = loaded.Find(i => i.Name == "gone")
                ?? throw new Exception("missing entry was dropped from config");
            Assert(goneItem.IsMissing, "unavailable entry must be flagged IsMissing");

            DockItem presentItem = loaded.Find(i => i.Name == "present")
                ?? throw new Exception("present entry was lost");
            Assert(!presentItem.IsMissing, "available entry must not be flagged");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    // ---------------- P0-2：允许空 Dock ----------------

    private static void EmptyListStaysEmpty()
    {
        string dir = NewTempDir();
        try
        {
            var service = new DockConfigService(dir);
            service.Save(Array.Empty<DockItem>());

            List<DockItem> loaded = service.Load();
            Assert(loaded.Count == 0, $"empty dock must stay empty, got {loaded.Count} entries");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void NoFileReturnsDefaults()
    {
        string dir = NewTempDir();
        try
        {
            var service = new DockConfigService(dir);
            Assert(!service.Exists, "config should not exist yet");

            List<DockItem> loaded = service.Load();
            Assert(loaded.Count > 0, "first run must provide default entries");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    // ---------------- P0-5：原子写与备份 ----------------

    private static void ReSaveCreatesBackup()
    {
        string dir = NewTempDir();
        try
        {
            string file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "x");

            var service = new DockConfigService(dir);
            service.Save(new[] { new DockItem { Name = "first", Path = file } });
            Assert(!File.Exists(service.BackupPath), "no backup expected on first save");

            service.Save(new[] { new DockItem { Name = "second", Path = file } });
            Assert(File.Exists(service.BackupPath), "second save must leave a .bak copy");

            string backupText = File.ReadAllText(service.BackupPath);
            Assert(backupText.Contains("first"), "backup must hold the previous content");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void CorruptFileFallsBack()
    {
        string dir = NewTempDir();
        try
        {
            string file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "x");

            var service = new DockConfigService(dir);
            service.Save(new[] { new DockItem { Name = "one", Path = file } });
            service.Save(new[] { new DockItem { Name = "two", Path = file } });

            // 模拟写入中断造成的损坏：文件有内容但解析不出条目。
            File.WriteAllText(service.FilePath, "\0\0\0");

            List<DockItem> loaded = service.Load();

            // 第二次保存时 .bak 保存的是第一次的内容（one），应从备份恢复出来。
            Assert(loaded.Count > 0, "corrupt config must fall back to backup instead of returning nothing");
            Assert(
                loaded.Exists(i => i.Name == "one"),
                "backup must be used to recover the previous entries");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void SaveLeavesNoTempFile()
    {
        string dir = NewTempDir();
        try
        {
            string file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "x");

            var service = new DockConfigService(dir);
            service.Save(new[] { new DockItem { Name = "only", Path = file } });

            string temp = service.FilePath + ".tmp";
            Assert(!File.Exists(temp), "atomic save must not leave a .tmp file behind");
            Assert(File.Exists(service.FilePath), "config file must exist after save");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    // ---------------- c11：任务栏控制器接口（与桌面图标共用核心） ----------------

    private static void TaskbarControllerInitialVisibility()
    {
        string dir = NewTempDir();
        try
        {
            bool expected = !TaskbarService.TryGetVisible(out bool visible) || visible;
            var controller = new TaskbarVisibilityController(dir);
            Assert(controller.DesiredVisible == expected, "任务栏初始状态应与系统一致");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void TaskbarRecoverStaleWithoutFlagIsNoOp()
    {
        string dir = NewTempDir();
        try
        {
            TaskbarVisibilityController.RecoverStaleState(dir);
            Assert(
                !File.Exists(Path.Combine(dir, "taskbar-hidden.flag")),
                "无标记时不应产生任务栏标记文件");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    // ---------------- c11：共用三层保障核心（用假目标，不碰真实系统） ----------------

    /// <summary>可控的假目标：记录调用、返回预设结果，避免测试操作真实 explorer。</summary>
    private sealed class FakeTarget : IVisibilityTarget
    {
        public string DisplayName => "测试目标";
        public bool Visible = true;
        public bool Ready = true;
        public bool SetResult = true;
        public int SetCalls;
        public bool LastSetTarget;

        public bool TrySetVisible(bool visible, out string error)
        {
            SetCalls++;
            LastSetTarget = visible;
            error = string.Empty;
            if (SetResult)
            {
                Visible = visible;
            }
            return SetResult;
        }

        public bool TryGetVisible(out bool visible)
        {
            visible = Visible;
            return Ready;
        }
    }

    private static void CoreHiddenWritesFlag()
    {
        string dir = NewTempDir();
        try
        {
            var target = new FakeTarget();
            var core = new VisibilityController(dir, "test.flag", target);
            Assert(core.SetVisible(false, out _), "假目标应成功");
            Assert(!core.DesiredVisible, "隐藏后期望状态应为不可见");
            Assert(File.Exists(Path.Combine(dir, "test.flag")), "隐藏时必须写残留标记");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void CoreVisibleClearsFlag()
    {
        string dir = NewTempDir();
        try
        {
            var target = new FakeTarget();
            var core = new VisibilityController(dir, "test.flag", target);
            core.SetVisible(false, out _);
            core.SetVisible(true, out _);
            Assert(core.DesiredVisible, "恢复后期望状态应为可见");
            Assert(!File.Exists(Path.Combine(dir, "test.flag")), "恢复可见时必须清除标记");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void CoreRecoverStaleRestores()
    {
        string dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "test.flag"), "pid=1");
            var target = new FakeTarget { Visible = false };
            VisibilityController.RecoverStaleState(dir, "test.flag", target);
            Assert(target.LastSetTarget, "兜底应调用「显示」");
            Assert(target.Visible, "兜底后目标应可见");
            Assert(!File.Exists(Path.Combine(dir, "test.flag")), "兜底成功后应清除残留标记");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void CatalogSmartDedupePrefersPrimaryAndHostArgs()
    {
        string dir = NewTempDir();
        try
        {
            string exe = Path.Combine(dir, "tool.exe");
            File.WriteAllText(exe, "x");
            string secondary = MakeLnk(dir, "Tool (Safe Mode)", exe, null);
            string primary = MakeLnk(dir, "Tool", exe, null);
            var entries = new List<ScanEntry>
            {
                new() { Name = "Tool (Safe Mode)", Path = secondary },
                new() { Name = "Tool", Path = primary },
            };
            ProgramShortcuts.ClassifyAll(entries, Array.Empty<string>());
            Assert(entries[1].Category == ScanCategory.Recommended, "同目标 exe 应择优保留主入口而非按字母先到先得");
            Assert(entries[0].Category == ScanCategory.Duplicate, "带 Safe Mode 的辅助入口应标记为重复");

            // 宿主程序（如 cmd.exe）带不同参数启动不同工具时，不应互相去重。
            string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            string p1 = MakeLnkWithArgs(dir, "Dev Prompt A", cmd, "/k echo A");
            string p2 = MakeLnkWithArgs(dir, "Dev Prompt B", cmd, "/k echo B");
            var hosts = new List<ScanEntry>
            {
                new() { Name = "Dev Prompt A", Path = p1 },
                new() { Name = "Dev Prompt B", Path = p2 },
            };
            ProgramShortcuts.ClassifyAll(hosts, Array.Empty<string>());
            Assert(hosts.All(h => h.Category == ScanCategory.Recommended), "宿主程序带不同参数时应全部保留");
        }
        finally { Cleanup(dir); }
    }

    private static string MakeLnkWithArgs(string dir, string name, string target, string args)
    {
        string path = Path.Combine(dir, name + ".lnk");
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!);
        object link = ((dynamic)shell).CreateShortcut(path);
        ((dynamic)link).TargetPath = target;
        ((dynamic)link).Arguments = args;
        ((dynamic)link).Save();
        System.Runtime.InteropServices.Marshal.ReleaseComObject(link);
        System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
        return path;
    }

    private static void CatalogSmartCategoriesGroupsCleanly()
    {
        var entries = new List<ScanEntry>
        {
            new() { Name = "Visual Studio Code", Path = "C:\\a\\code.lnk", RelDir = "Visual Studio Code" },
            new() { Name = "MATLAB R2024a", Path = "C:\\a\\matlab.lnk", RelDir = "MATLAB" },
            new() { Name = "Google Chrome", Path = "C:\\a\\chrome.lnk", RelDir = "" },
            new() { Name = "微信", Path = "C:\\a\\wechat.lnk", RelDir = "微信" },
            new() { Name = "Steam", Path = "C:\\a\\steam.lnk", RelDir = "Steam" },
            new() { Name = "PotPlayer", Path = "C:\\a\\pot.lnk", RelDir = "" },
            new() { Name = "WPS Office", Path = "C:\\a\\wps.lnk", RelDir = "" },
            new() { Name = "7-Zip", Path = "C:\\a\\7z.lnk", RelDir = "7-Zip" },
            // 同独立目录 >=3 项独立成卡
            new() { Name = "Alpha Studio", Path = "C:\\a\\a1.lnk", RelDir = "AcmeSuite" },
            new() { Name = "Beta Runner", Path = "C:\\a\\a2.lnk", RelDir = "AcmeSuite" },
            new() { Name = "Gamma Inspector", Path = "C:\\a\\a3.lnk", RelDir = "AcmeSuite" },
            // 零散单应用归入「其他应用」
            new() { Name = "Solo Utility", Path = "C:\\a\\solo.lnk", RelDir = "TinyVendor" },
        };
        var groups = ProgramShortcuts.BuildGroups(entries);
        Assert(groups.Any(g => g.Key == "dev" && g.Entries.Count == 2), "开发与工程应聚合 VS Code 与 MATLAB");
        Assert(groups.Any(g => g.Key == "comm" && g.Entries.Count == 2), "网络与通讯应聚合 Chrome 与微信");
        Assert(groups.Any(g => g.Key == "game" && g.Entries.Count == 1), "游戏类应命中 Steam");
        Assert(groups.Any(g => g.Key == "media" && g.Entries.Count == 1), "影音类应命中 PotPlayer");
        Assert(groups.Any(g => g.Key == "office" && g.Entries.Count == 1), "办公类应命中 WPS");
        Assert(groups.Any(g => g.Key == "system" && g.Entries.Count == 1), "系统工具应命中 7-Zip");
        Assert(groups.Any(g => g.Title == "AcmeSuite" && g.Entries.Count == 3), "满 3 项的独立目录应成独立卡片");
        Assert(groups.Any(g => g.Key == "other" && g.Entries.Count == 1 && g.Entries[0].Name == "Solo Utility"), "零散单应用归入其他应用");
    }

    private static void CatalogUnifiedSearchDedupAndOrder()
    {
        var mine = new List<DockItem>
        {
            new() { Name = "常用工具", Children = new List<DockItem> { new() { Name = "Code Editor", Path = "C:\\a\\code.lnk" } } },
        };
        var source = new List<ScanEntry>
        {
            new() { Name = "Code Editor", Path = "C:\\a\\code.lnk", Category = ScanCategory.Existing },
            new() { Name = "Code Helper", Path = "C:\\a\\helper.lnk", Category = ScanCategory.Recommended },
            new() { Name = "Uninstall Code", Path = "C:\\a\\unins.lnk", Category = ScanCategory.Maintenance },
        };

        var normal = AppCatalog.SearchCombined(mine, source, "Code", includeAuxiliary: false);
        Assert(normal.Count == 2, "跨源搜索应去重并默认隐藏辅助项");
        Assert(normal[0].Path == "C:\\a\\code.lnk" && normal[1].Path == "C:\\a\\helper.lnk", "我的应用排在前，全部应用补充在后");

        var withAux = AppCatalog.SearchCombined(mine, source, "Code", includeAuxiliary: true);
        Assert(withAux.Count == 3, "开启显示辅助项后可搜到卸载器");
    }

    private static void CatalogFilterBeatsKnownAndSuitePrimary()
    {
        var noise = new List<ScanEntry>
        {
            new() { Name = "卸载微信", Path = "C:\\m\\u1.lnk", RelDir = "微信" },
            new() { Name = "Activate MATLAB R2024a", Path = "C:\\m\\act.lnk", RelDir = "MATLAB" },
            new() { Name = "Deactivate MATLAB R2024a", Path = "C:\\m\\deact.lnk", RelDir = "MATLAB" },
            new() { Name = "Git FAQs (Frequently Asked Questions)", Path = "C:\\m\\faq.url", RelDir = "Git" },
            new() { Name = "Git Release Notes", Path = "C:\\m\\rn.lnk", RelDir = "Git" },
            new() { Name = "Install Additional Tools", Path = "C:\\m\\inst.lnk", RelDir = "Node.js" },
        };
        ProgramShortcuts.ClassifyAll(noise, noise.Select(n => n.Path));
        Assert(noise.All(n => n.IsAuxiliary), "卸载/激活/FAQ/Release Notes 即使曾在清单中也全部归入辅助项");

        var suite = new List<ScanEntry>
        {
            new() { Name = "Git CMD", Path = "C:\\m\\git-cmd.exe", RelDir = "Git" },
            new() { Name = "Git GUI", Path = "C:\\m\\git-gui.exe", RelDir = "Git" },
            new() { Name = "Git Bash", Path = "C:\\m\\git-bash.exe", RelDir = "Git" },
            new() { Name = "Word", Path = "C:\\m\\winword.exe", RelDir = "Microsoft Office" },
            new() { Name = "Excel", Path = "C:\\m\\excel.exe", RelDir = "Microsoft Office" },
            new() { Name = "PowerPoint", Path = "C:\\m\\powerpnt.exe", RelDir = "Microsoft Office" },
        };
        ProgramShortcuts.ClassifyAll(suite, Array.Empty<string>());
        var gitVisible = suite.Where(s => s.RelDir == "Git" && !s.IsAuxiliary).ToList();
        Assert(gitVisible.Count == 1 && gitVisible[0].Name == "Git Bash", "Git 套件只保留主入口 Git Bash");
        var officeVisible = suite.Where(s => s.RelDir == "Microsoft Office" && !s.IsAuxiliary).ToList();
        Assert(officeVisible.Count == 3, "Microsoft Office 等多应用目录不误合并");
    }

    private static void CatalogSearchDedupesByTargetUrl()
    {
        string dir = NewTempDir();
        try
        {
            string desktopUrl = Path.Combine(dir, "desktop_mhw.url");
            string startUrl = Path.Combine(dir, "start_mhw.url");
            string content = "[InternetShortcut]\r\nURL=steam://rungameid/582010\r\n";
            File.WriteAllText(desktopUrl, content);
            File.WriteAllText(startUrl, content);

            var mine = new List<DockItem> { new() { Name = "Monster Hunter World", Path = desktopUrl } };
            var source = new List<ScanEntry> { new() { Name = "Monster Hunter World", Path = startUrl, Category = ScanCategory.Recommended } };

            var found = AppCatalog.SearchCombined(mine, source, "monster", includeAuxiliary: false);
            Assert(found.Count == 1 && found[0].Path == desktopUrl, "不同路径指向同一 Steam URL 应去重且保留我的应用项");
            Assert(AppCatalog.ContainsPath(mine, startUrl), "同目标 URL 应识别为已在我的应用中");
        }
        finally { Cleanup(dir); }
    }

    private static void ImportRemoveEntriesKeepsGroups()
    {
        var catalog = new List<DockItem> { new DockItem { Name = "G", Children = new List<DockItem> { new DockItem { Name = "B", Path = "C:\\b.exe" } } } };
        int removed = AppCatalog.RemovePaths(catalog, new[] { "C:\\b.exe" }, null);
        Assert(removed == 1 && catalog.Count == 1 && catalog[0].Children!.Count == 0, "手动移除不删分组");
    }

    private static void ImportDockFileFormatUnchanged()
    {
        string dir = NewTempDir();
        try
        {
            var config = new DockConfigService(dir);
            config.Catalog.Add(new DockItem { Name = "X", Path = "C:\\x.exe" });
            config.Save(new List<DockItem>());
            var lines = File.ReadAllLines(Path.Combine(dir, "dock.txt"));
            Assert(lines.All(l => l.StartsWith("[g]") || l.Contains("\t") || l.StartsWith("[recent-v1]") || l.StartsWith("[apps-v1]")),
                "dock.txt 格式稳定，旧版可安全读取");
        }
        finally { Cleanup(dir); }
    }


    private static void AvoidanceEdgeRevealUnderDodge()
    {
        var policy = new DockAvoidance();
        policy.Reset(0);
        Assert(!policy.Show(1000, false, true, false, false, true, false, 800), "触底首帧不立即唤出");
        Assert(policy.Show(1200, false, true, false, false, true, false, 800), "停留满 dwell 后唤出（即使被遮挡）");
    }

    private static void AvoidanceFullScreenSuppress()
    {
        var policy = new DockAvoidance();
        policy.Reset(0);
        Assert(!policy.Show(1000, false, true, true, false, true, true, 800), "真全屏抑制触底");
        Assert(!policy.Show(5000, true, true, true, false, false, true, 800), "真全屏下已展开也收起");
    }

    private static void AvoidanceIndependentControllers()
    {
        var dock = new DockAvoidance();
        var status = new DockAvoidance();
        dock.Reset(0); status.Reset(0);
        Assert(dock.Show(1000, true, false, true, false, false, false, 800), "主栏停留保持");
        Assert(!status.Show(1000, false, false, false, false, true, false, 800), "状态区独立判定不随主栏");
        Assert(status.Show(1000, false, true, false, false, true, false, 800) == false, "状态区触底首帧不唤出");
        Assert(status.Show(1200, false, true, false, false, true, false, 800), "状态区触底停留后独立唤出");
    }

    private static void SearchScanDepthAndTruncation()
    {
        string dir = NewTempDir();
        try
        {
            string cur = dir;
            for (int d = 0; d < 8; d++)
            {
                File.WriteAllText(Path.Combine(cur, "f" + d + ".docx"), "x");
                cur = Path.Combine(cur, "sub" + d);
                Directory.CreateDirectory(cur);
            }
            var shallow = DesktopSearchService.Scan(dir, 500, 3);
            Assert(shallow.Files.Count == 4 && !shallow.Truncated, "深度限制生效（0..3 层）");
            var capped = DesktopSearchService.Scan(dir, 2, 8);
            Assert(capped.Files.Count == 2 && capped.Truncated, "上限标记 Truncated");
            var full = DesktopSearchService.Scan(dir, 500, 8);
            Assert(full.Files.Count == 8, "限深内全部找到");
        }
        finally { Cleanup(dir); }
    }

    private static void VersionCompareOrder()
    {
        Assert(VersionCompare.Compare("0.2.0-preview.10", "0.2.0-preview.9") > 0, "preview.10 高于 preview.9");
        Assert(VersionCompare.Compare("0.2.0", "0.2.0-preview.9") > 0, "正式版高于同号预发布");
        Assert(VersionCompare.Compare("0.2.0-preview.7", "0.2.0-preview.7") == 0, "同版本相等");
        Assert(VersionCompare.Compare("0.10.0", "0.9.0") > 0, "次版本数值比较");
        Assert(VersionCompare.Compare("v0.2.0-preview.7", "0.2.0-preview.7") == 0, "容忍 v 前缀");
        Assert(VersionCompare.Compare("garbage", "0.2.0") < 0, "非法版本视为最旧");
        Assert(VersionCompare.IsPrerelease("0.2.0-preview.7") && !VersionCompare.IsPrerelease("0.2.0"), "预发布识别");
    }

    private static void UpdateCheckerChannelAndDowngrade()
    {
        string json = "[{\"tag_name\":\"v0.2.0-preview.8\",\"prerelease\":true,\"draft\":false,\"assets\":[]}," +
            "{\"tag_name\":\"v0.2.0\",\"prerelease\":false,\"draft\":false,\"assets\":[]}," +
            "{\"tag_name\":\"v0.3.0-draft\",\"prerelease\":false,\"draft\":true,\"assets\":[]}]";
        var releases = UpdateChecker.ParseReleases(json);
        Assert(releases.Count == 2, "草稿被过滤");
        var stable = UpdateChecker.SelectLatest(releases, 0, "0.2.0-preview.7");
        Assert(stable != null && stable.Tag == "v0.2.0", "稳定通道只取正式版");
        var preview = UpdateChecker.SelectLatest(releases, 1, "0.2.0-preview.7");
        Assert(preview != null && preview.Tag == "v0.2.0", "预览通道取最高版本");
        Assert(UpdateChecker.SelectLatest(releases, 1, "0.2.0") == null, "不降级");
    }

    private static void ImportClassifyRules()
    {
        Assert(ProgramShortcuts.Classify("Uninstall Foo", "C:\\a\\unins000.exe", false, false) == ScanCategory.Maintenance, "卸载器归维护类");
        Assert(ProgramShortcuts.Classify("Foo", "C:\\a\\setup.exe", false, false) == ScanCategory.Maintenance, "setup 归维护类");
        Assert(ProgramShortcuts.Classify("Foo Documentation", "C:\\a\\doc.pdf", false, false) == ScanCategory.Document, "文档归文档类");
        Assert(ProgramShortcuts.Classify("Foo", "https://example.com", false, false) == ScanCategory.Document, "网页归文档类");
        Assert(ProgramShortcuts.Classify("Foo", "C:\\a\\foo.lnk", true, false) == ScanCategory.Missing, "目标失效归失效类");
        Assert(ProgramShortcuts.Classify("Foo", "C:\\a\\foo.exe", false, true) == ScanCategory.Existing, "正常应用已存在归已存在类");
        Assert(ProgramShortcuts.Classify("卸载微信", "C:\\a\\uninst.lnk", false, true) == ScanCategory.Maintenance, "卸载器即使曾在清单中也必须过滤");
        Assert(ProgramShortcuts.Classify("Foo", "C:\\a\\foo.exe", false, false) == ScanCategory.Recommended, "正常应用归推荐");
        Assert(ProgramShortcuts.Classify("Counter-Strike", "C:\\a\\cs.url", false, false) == ScanCategory.Recommended, "steam 协议归推荐");
    }

    private static void ImportDedupeByTarget()
    {
        string dir = NewTempDir();
        try
        {
            string exe = Path.Combine(dir, "app.exe");
            File.WriteAllText(exe, "x");
            string a = MakeLnk(dir, "App", exe, null);
            string b = MakeLnk(dir, "App (2)", exe, null);
            var entries = new List<ScanEntry>
            {
                new() { Name = "App", Path = a },
                new() { Name = "App (2)", Path = b },
            };
            ProgramShortcuts.ClassifyAll(entries, Array.Empty<string>());
            Assert(entries[0].Category == ScanCategory.Recommended, "首个入口为推荐");
            Assert(entries[1].Category == ScanCategory.Duplicate, "同目标 exe 的后续入口标记重复");
        }
        finally { Cleanup(dir); }
    }

    private static void ImportScanMetadata()
    {
        string dir = NewTempDir();
        try
        {
            string root = Path.Combine(dir, "menu");
            string sub = Path.Combine(root, "Games");
            Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(sub, "GameA.exe"), "x");
            File.WriteAllText(Path.Combine(root, "ToolB.lnk"), "x");
            var entries = ProgramShortcuts.Scan(new[] { root });
            Assert(entries.Count == 2, "扫描到两个入口");
            var game = entries.First(e => e.Name == "GameA");
            Assert(game.RelDir == "Games" && game.Menu == "个人", "保留相对目录与来源菜单");
            var tool = entries.First(e => e.Name == "ToolB");
            Assert(tool.RelDir == "", "根目录条目相对目录为空");
        }
        finally { Cleanup(dir); }
    }


    private static string Notepad => Path.Combine(Environment.SystemDirectory, "notepad.exe");

    private static string MakeLnk(string dir, string name, string target, string? iconLocation)
    {
        string path = Path.Combine(dir, name + ".lnk");
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!);
        object link = ((dynamic)shell).CreateShortcut(path);
        ((dynamic)link).TargetPath = target;
        if (iconLocation != null) ((dynamic)link).IconLocation = iconLocation;
        ((dynamic)link).Save();
        System.Runtime.InteropServices.Marshal.ReleaseComObject(link);
        System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
        return path;
    }

    private static void ResolverSplitIconLocation()
    {
        string baseDir = NewTempDir();
        try
        {
            var (f1, i1) = ShortcutResolver.SplitIconLocation("\"" + Path.Combine(baseDir, "a.ico") + ",2\"", baseDir);
            Assert(f1 == Path.Combine(baseDir, "a.ico") && i1 == 2, "去引号并拆分索引");
            var (f2, i2) = ShortcutResolver.SplitIconLocation(Path.Combine(baseDir, "b.dll") + ",-5", baseDir);
            Assert(i2 == -5 && f2 == Path.Combine(baseDir, "b.dll"), "支持负资源 ID");
            var (f3, _) = ShortcutResolver.SplitIconLocation("%SystemRoot%\\system32\\shell32.dll,0", baseDir);
            Assert(f3 == Path.Combine(Environment.SystemDirectory, "shell32.dll"), "展开环境变量");
            var (f4, _) = ShortcutResolver.SplitIconLocation("icons\\c.ico", baseDir);
            Assert(f4 == Path.Combine(baseDir, "icons", "c.ico"), "相对路径按所在目录解析");
            var (f5, _) = ShortcutResolver.SplitIconLocation(",0", baseDir);
            Assert(f5 == null, "空路径视为未指定");
            var (f6, i6) = ShortcutResolver.SplitIconLocation(null, baseDir);
            Assert(f6 == null && i6 == 0, "null 视为未指定");
            var (f7, i7) = ShortcutResolver.SplitIconLocation(Path.Combine(baseDir, "d.ico"), baseDir);
            Assert(f7 == Path.Combine(baseDir, "d.ico") && i7 == 0, "无索引默认 0");
        }
        finally { Cleanup(baseDir); }
    }

    private static void ResolverReadUrlEncodings()
    {
        string dir = NewTempDir();
        try
        {
            string utf8 = Path.Combine(dir, "utf8.url");
            File.WriteAllText(utf8, "[InternetShortcut]\nURL=steam://rungameid/1\nIconFile=中文\\游戏.ico\nIconIndex=-3\n", new UTF8Encoding(true));
            var u1 = ShortcutResolver.ReadUrl(utf8);
            Assert(u1.IconFile == "中文\\游戏.ico" && u1.IconIndex == -3 && u1.Url == "steam://rungameid/1", "UTF-8 BOM 中文路径");
            string utf16 = Path.Combine(dir, "utf16.url");
            File.WriteAllText(utf16, "[InternetShortcut]\nIconFile=x.ico\n", Encoding.Unicode);
            Assert(ShortcutResolver.ReadUrl(utf16).IconFile == "x.ico", "UTF-16 LE");
            string ansi = Path.Combine(dir, "ansi.url");
            string ansiName = Encoding.Default.CodePage == 936 ? "中文目录" : "ansi-dir";
            File.WriteAllText(ansi, "[InternetShortcut]\nIconFile=" + ansiName + "\\g.ico\n", Encoding.Default);
            Assert(ShortcutResolver.ReadUrl(ansi).IconFile == ansiName + "\\g.ico", "系统 ANSI 编码");
            string plain = Path.Combine(dir, "plain.url");
            File.WriteAllText(plain, "[InternetShortcut]\nURL=https://example.com\n", new UTF8Encoding(false));
            var u4 = ShortcutResolver.ReadUrl(plain);
            Assert(u4.IconFile == null && u4.Url == "https://example.com", "缺失 IconFile 返回 null");
        }
        finally { Cleanup(dir); }
    }

    private static void ResolverSteamCandidates()
    {
        var list = new List<string>(ShortcutResolver.SteamCandidates("steam://rungameid/730", "S:\\Steam", "abc.ico"));
        Assert(list.Count == 3 && list[0] == Path.Combine("S:\\Steam", "steam", "games", "abc.ico") &&
            list[1] == Path.Combine("S:\\Steam", "appcache", "librarycache", "730_icon.jpg") &&
            list[2] == Path.Combine("S:\\Steam", "steam.exe"), "Steam 三层兜底顺序");
        Assert(!new List<string>(ShortcutResolver.SteamCandidates("https://example.com", "S:\\Steam", null)).Any(), "非 Steam 链接无候选");
        Assert(!new List<string>(ShortcutResolver.SteamCandidates("steam://rungameid/abc", "S:\\Steam", null)).Any(), "非法 id 无候选");
        Assert(!new List<string>(ShortcutResolver.SteamCandidates("steam://rungameid/730", null, null)).Any(), "未安装 Steam 无候选");
    }

    private static void ResolverCollectRewritesRelativeIcon()
    {
        string dir = NewTempDir();
        try
        {
            string data = Path.Combine(dir, "data"), desktop = Path.Combine(dir, "desktop");
            Directory.CreateDirectory(desktop);
            string url = Path.Combine(desktop, "game.url");
            File.WriteAllText(url, "[InternetShortcut]\nURL=steam://rungameid/1\nIconFile=icons\\game.ico\n", new UTF8Encoding(false));
            var store = new ShortcutStore(data, desktop);
            string moved = store.Collect(url);
            Assert(moved != url && File.Exists(moved), "收纳应移动副本");
            var info = ShortcutResolver.ReadUrl(moved);
            Assert(info.IconFile == Path.Combine(desktop, "icons", "game.ico"), "相对 IconFile 改写为原目录绝对路径");
            Assert(!File.Exists(url), "原件已移走");
        }
        finally { Cleanup(dir); }
    }

    private static void IconUrlExplicitIcon()
    {
        string dir = NewTempDir();
        try
        {
            string url = Path.Combine(dir, "app.url");
            File.WriteAllText(url, "[InternetShortcut]\nURL=https://example.com\nIconFile=" + Notepad + "\nIconIndex=0\n", new UTF8Encoding(false));
            Assert(IconService.GetIcon(url) != null, ".url 显式 IconFile 应能取图");
        }
        finally { Cleanup(dir); }
    }

    private static void IconLnkBrokenIconFallsBackToTarget()
    {
        string dir = NewTempDir();
        try
        {
            string lnk = MakeLnk(dir, "fallback", Notepad, Path.Combine(dir, "missing.dll") + ",0");
            Assert(IconService.GetIcon(lnk) != null, "显式图标失效应回退目标 exe");
        }
        finally { Cleanup(dir); }
    }

    private static void IconLnkAllMissingIsNull()
    {
        string dir = NewTempDir();
        try
        {
            string lnk = MakeLnk(dir, "broken", Path.Combine(dir, "gone.exe"), Path.Combine(dir, "missing.dll") + ",0");
            Assert(IconService.GetIcon(lnk) == null, "目标与图标均失效应返回 null 交占位符");
        }
        finally { Cleanup(dir); }
    }

    private static void IconGenericUnknownIsNull()
    {
        string dir = NewTempDir();
        try
        {
            string file = Path.Combine(dir, "sample.tuckdock-noassoc");
            File.WriteAllText(file, "x");
            Assert(IconService.GetIcon(file) == null, "泛型未知文件图标应被拒绝");
        }
        finally { Cleanup(dir); }
    }


    private static void CoreSyncRehides()
    {
        string dir = NewTempDir();
        try
        {
            var target = new FakeTarget();
            var core = new VisibilityController(dir, "test.flag", target);
            core.SetVisible(false, out _);   // 期望隐藏
            target.Visible = true;           // 模拟 explorer 重启后外部恢复
            int before = target.SetCalls;
            core.SyncToDesired();
            Assert(target.SetCalls > before, "校正应再次调用设置");
            Assert(!target.LastSetTarget, "校正应重新隐藏");
            Assert(!target.Visible, "校正后目标应回到隐藏");
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static void NativeTrayPrepareAndReuseBeforeHide()
    {
        IntPtr hwnd = new(0x1001);
        bool visible = true;
        int findCalls = 0;
        int invokes = 0;

        var tray = new NativeTray(
            () => hwnd,
            () => visible,
            h =>
            {
                System.Threading.Interlocked.Increment(ref findCalls);
                System.Threading.Thread.Sleep(40);
                // 模拟真实 Windows 行为：任务栏一旦隐藏就查不到按钮树。
                if (!visible) return null;
                return () => System.Threading.Interlocked.Increment(ref invokes);
            },
            waitMs: 1000);

        // 1) 启动预热 + 立刻准备隐藏：必须等查找完成再放行，后续隐藏后 Toggle 才能命中。
        tray.Prewarm();
        tray.Prepare();
        visible = false;
        Assert(tray.Toggle(), "隐藏前准备完成后，隐藏状态下应能打开原生托盘");
        Assert(invokes == 1 && findCalls == 1, "Prewarm 与 Prepare 应共享同一次查找，不重复覆盖");

        // 2) 已有同句柄有效缓存时，再次 Prepare 直接复用，不触发新查找，也不被隐藏后的空树覆盖。
        tray.Prepare();
        Assert(findCalls == 1, "同句柄有效缓存应直接复用（0ms）");
        Assert(tray.Toggle() && invokes == 2, "复用的缓存仍可正常触发");

        // 3) Explorer 重启导致任务栏句柄变化：任务栏恢复可见后重新查找并生效。
        hwnd = new IntPtr(0x2002);
        visible = true;
        tray.Prepare();
        visible = false;
        Assert(findCalls == 2, "任务栏句柄变化后应重新查找");
        Assert(tray.Toggle() && invokes == 3, "新句柄的托盘箭头应可正常触发");
    }

    private static void AvoidanceCustomTitleBarFullScreen()
    {
        var full = new AreaRect(0, 0, 2560, 1440);
        Assert(DockAvoidance.FullScreen(full, 1440, 2560, 1440, zoomed: false, caption: true),
            "自绘标题栏 F11 全屏（保留 WS_CAPTION 但客户区铺满整屏）应识别为真全屏");
        Assert(!DockAvoidance.FullScreen(full, 1400, 2560, 1440, zoomed: false, caption: true),
            "带常规标题栏的非最大化铺满窗口不误判为真全屏");
        Assert(!DockAvoidance.FullScreen(full, 1440, 2560, 1440, zoomed: true, caption: true),
            "普通最大化窗口仍允许触底唤出，不判为真全屏");
    }

    private static void AvoidanceFastWithWindowsSlowOnDesktop()
    {
        string dir = NewTempDir();
        try
        {
            var prefs = new AppSettings(dir) { IdleMs = 1500, DesktopIdleMs = 6000, SmartHide = false };
            prefs.Save();
            var loaded = new AppSettings(dir);
            loaded.Load();
            Assert(loaded.DesktopIdleMs == 6000, "DesktopIdleMs 应正确持久化");
            Assert(DockAvoidance.DelayFor(loaded, anyWindow: true, 800) == 1500, "有窗口时应采用快收延迟");
            Assert(DockAvoidance.DelayFor(loaded, anyWindow: false, 800) == 6000, "纯桌面无窗口时应采用慢收延迟");

            var policy = new DockAvoidance();
            policy.Reset(0);
            // 有窗口：1500ms 即收起
            Assert(!policy.Show(1500, true, false, false, false, true, false,
                DockAvoidance.DelayFor(loaded, anyWindow: true, 800)), "有窗口 1.5s 快收");
            // 无窗口：1500ms 仍显示，6000ms 才慢收
            policy.Reset(0);
            Assert(policy.Show(2000, true, false, false, false, true, false,
                DockAvoidance.DelayFor(loaded, anyWindow: false, 800)), "无窗口 2s 时保持显示");
            Assert(!policy.Show(6000, true, false, false, false, true, false,
                DockAvoidance.DelayFor(loaded, anyWindow: false, 800)), "无窗口 6s 后慢收");
        }
        finally { Cleanup(dir); }
    }

    private static void SettingsPresetsMatchAndPreserveCustom()
    {
        Assert(AppSettings.HideSpeedTier(800) == 0 && AppSettings.HideSpeedTier(1500) == 1 && AppSettings.HideSpeedTier(3000) == 2, "收起速度三档匹配");
        Assert(AppSettings.HideSpeedTier(2250) == 3 && AppSettings.HideSpeedMs(3, 2250) == 2250, "自定义收起速度不被改写");
        Assert(AppSettings.DesktopSpeedTier(3000) == 0 && AppSettings.DesktopSpeedTier(6000) == 1 && AppSettings.DesktopSpeedTier(12000) == 2, "桌面慢收三档匹配");
        Assert(AppSettings.DesktopSpeedTier(7500) == 3 && AppSettings.DesktopSpeedMs(3, 7500) == 7500, "自定义桌面慢收不被改写");
        Assert(AppSettings.RevealSensitivityTier(60, 4) == 0 && AppSettings.RevealSensitivityTier(150, 2) == 1 && AppSettings.RevealSensitivityTier(300, 1) == 2, "弹出灵敏度三档匹配");
        Assert(AppSettings.RevealSensitivityTier(120, 3) == 3, "自定义灵敏度识别为自定义");
        var custom = AppSettings.RevealSensitivityValues(3, 120, 3);
        Assert(custom.EdgeMs == 120 && custom.EdgePixels == 3, "自定义灵敏度不被改写");
    }

    private static void ShortcutBenignSourceArgsResolvesToExe()
    {
        string dir = NewTempDir();
        try
        {
            string exe = Path.Combine(dir, "chrome.exe");
            File.WriteAllText(exe, "x");
            string chromeDesktop = MakeLnkWithArgs(dir, "Google Chrome", exe, "--source-shortcut-location=desktop");
            string chromeProfile = MakeLnkWithArgs(dir, "Chrome Work", exe, "--profile-directory=\"Profile 2\"");
            string chromeApp = MakeLnkWithArgs(dir, "Web App", exe, "--app=https://example.com");

            Assert(string.Equals(ShortcutExport.Target(chromeDesktop), exe, StringComparison.OrdinalIgnoreCase),
                "Chrome 带无害来源参数 --source-shortcut-location=desktop 时应解析为 exe 以合并运行图标");
            Assert(string.Equals(ShortcutExport.Target(chromeProfile), chromeProfile, StringComparison.OrdinalIgnoreCase),
                "带多账号参数的快捷方式应保留原 .lnk 不误合并");
            Assert(string.Equals(ShortcutExport.Target(chromeApp), chromeApp, StringComparison.OrdinalIgnoreCase),
                "带 --app= 的 PWA 快捷方式应保留原 .lnk 不误合并");
        }
        finally { Cleanup(dir); }
    }

    private static void StartupIntegrityPolicy()
    {
        Assert(DesktopIconService.EvaluateStartupIntegrity("Medium", "Medium") == StartupIntegrityAction.Allow,
            "Medium 正常放行");
        Assert(DesktopIconService.EvaluateStartupIntegrity("Low", "Medium") == StartupIntegrityAction.BlockLow,
            "Low 必须拦截");
        Assert(DesktopIconService.EvaluateStartupIntegrity("Low", "High") == StartupIntegrityAction.BlockLow,
            "任何外壳下 Low 都必须拦截");
        Assert(DesktopIconService.EvaluateStartupIntegrity("High", "High") == StartupIntegrityAction.Allow,
            "内置 Administrator 或关闭 UAC 时桌面同为 High，应静默放行");
        Assert(DesktopIconService.EvaluateStartupIntegrity("High", "Medium") == StartupIntegrityAction.AllowWithElevationNotice,
            "仅 TuckDock 以管理员启动时应放行并给温和提示");
        Assert(DesktopIconService.EvaluateStartupIntegrity("System", "Medium") == StartupIntegrityAction.AllowWithElevationNotice,
            "System 高于 Medium 外壳时应放行并给温和提示");
        Assert(DesktopIconService.EvaluateStartupIntegrity("High", null) == StartupIntegrityAction.Allow,
            "读取不到外壳级别时放行且不误报");
        Assert(DesktopIconService.EvaluateStartupIntegrity("unknown(test)", null) == StartupIntegrityAction.Allow,
            "未知级别不应一刀切拦截");
    }

    private static void UpdateInstallKindAndAssets()
    {
        string dir = NewTempDir();
        try
        {
            string exe = Path.Combine(dir, "TuckDock.exe");
            File.WriteAllText(exe, "old");
            Assert(UpdateService.DetectInstallKind(exe, null) == InstallKind.Portable, "无卸载器且无注册表命中时识别为便携版");
            Assert(UpdateService.DetectInstallKind(exe, dir) == InstallKind.Installer, "匹配注册表安装目录时识别为安装版");
            File.WriteAllText(Path.Combine(dir, "unins000.exe"), "unins");
            Assert(UpdateService.DetectInstallKind(exe, null) == InstallKind.Installer, "目录含 unins000.exe 时识别为安装版");

            var release = new ReleaseInfo
            {
                Tag = "v1.1.0",
                Assets = new List<UpdateAsset>
                {
                    new() { Name = "TuckDock-1.1.0-portable.zip", Url = "https://example.com/p.zip", Size = 100 },
                    new() { Name = "TuckDock-1.1.0-setup.exe", Url = "https://example.com/s.exe", Size = 200 },
                    new() { Name = "SHA256SUMS.txt", Url = "https://example.com/sums.txt", Size = 50 },
                },
            };
            var inst = UpdateService.SelectAssets(release, InstallKind.Installer);
            Assert(inst.Package?.Name == "TuckDock-1.1.0-setup.exe" && inst.Checksums?.Name == "SHA256SUMS.txt", "安装版匹配 setup.exe 与校验清单");
            var port = UpdateService.SelectAssets(release, InstallKind.Portable);
            Assert(port.Package?.Name == "TuckDock-1.1.0-portable.zip" && port.Checksums?.Name == "SHA256SUMS.txt", "便携版匹配 portable.zip 与校验清单");
        }
        finally { Cleanup(dir); }
    }

    private static void UpdateSha256SumsAndNotes()
    {
        string hashA = new string('a', 64);
        string hashB = new string('B', 64);
        string sums = $"\uFEFF{hashA}  TuckDock-1.1.0-portable.zip\r\n{hashB} *TuckDock-1.1.0-setup.exe\r\ninvalid line\r\n";
        Assert(UpdateService.ParseSha256Sums(sums, "TuckDock-1.1.0-portable.zip") == hashA, "兼容 UTF-8 BOM 解析 portable.zip 哈希");
        Assert(UpdateService.ParseSha256Sums(sums, "tuckdock-1.1.0-setup.exe") == hashB.ToLowerInvariant(), "忽略大小写与星号前缀并规范为小写");
        Assert(UpdateService.ParseSha256Sums(sums, "missing.zip") == null, "不存在的文件返回 null");

        string md = "# TuckDock v1.1.0\n\n## 修复\n- **设置不卡死**：修复 [关于页](https://example.com) 崩溃\n- 清理 `old` 代码\n\n**完整对比**：https://example.com/compare";
        string formatted = UpdateService.FormatReleaseNotes(md);
        Assert(!formatted.Contains("# TuckDock") && !formatted.Contains("**") && !formatted.Contains("`") && !formatted.Contains("完整对比"),
            "更新说明应清理 Markdown 符号与对比链接");
        Assert(formatted.Contains("【修复】") && formatted.Contains("• 设置不卡死：修复 关于页 崩溃"),
            "更新说明应保留清晰的分组标题与要点条目");
    }

    private static void UpdatePortableScriptEndToEnd()
    {
        string root = NewTempDir();
        try
        {
            // 1. 准备假便携目录（含旧 exe 和用户数据 data/dock.txt）
            string appDir = Path.Combine(root, "app");
            string dataDir = Path.Combine(appDir, "data");
            string workDir = Path.Combine(root, "work");
            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(workDir);

            string fakeExe = Path.Combine(appDir, "TuckDock.exe");
            string fakeCfg = Path.Combine(appDir, "TuckDock.exe.config");
            string userData = Path.Combine(dataDir, "dock.txt");
            File.WriteAllText(fakeExe, "OLD_BINARY");
            File.WriteAllText(fakeCfg, "OLD_CONFIG");
            File.WriteAllText(userData, "USER_PINNED_APPS");

            // 2. 用 System.IO.Compression（经 PowerShell Compress-Archive）制作新版便携包
            string stage = Path.Combine(root, "stage");
            Directory.CreateDirectory(stage);
            File.WriteAllText(Path.Combine(stage, "TuckDock.exe"), "NEW_BINARY_1_1_0");
            File.WriteAllText(Path.Combine(stage, "TuckDock.exe.config"), "NEW_CONFIG_1_1_0");
            string zipPath = Path.Combine(workDir, "TuckDock-1.1.0-portable.zip");
            RunPs($"Compress-Archive -Path '{stage}\\*' -DestinationPath '{zipPath}' -Force");

            // 3. 生成脚本（传入不存在的 PID 以便立刻执行；替换掉最后的 Start-Process 免得尝试执行纯文本假 exe）
            var plan = new UpdatePlan
            {
                Kind = InstallKind.Portable,
                ProcessId = 999999,
                PackagePath = zipPath,
                TargetDir = appDir,
                TargetExe = fakeExe,
                WorkDir = workDir,
            };
            string script = UpdateService.BuildUpdateScript(plan)
                .Replace("Start-Process -FilePath $targetExe", "$null = 'skip-launch-in-unit-test'");
            string scriptPath = Path.Combine(workDir, "apply.ps1");
            File.WriteAllText(scriptPath, script, new System.Text.UTF8Encoding(true));

            RunPs($"& '{scriptPath}'");
            Assert(File.ReadAllText(fakeExe) == "NEW_BINARY_1_1_0", "便携更新脚本应将 TuckDock.exe 替换为新版");
            Assert(File.ReadAllText(fakeCfg) == "NEW_CONFIG_1_1_0", "便携更新脚本应同步替换配置文件");
            Assert(File.ReadAllText(userData) == "USER_PINNED_APPS", "便携更新绝不得触碰用户数据目录");
            Assert(!Directory.Exists(workDir), "更新完成后应清理临时工作目录");

            // 4. 损坏 ZIP 场景：验证不破坏现有旧程序
            string badWork = Path.Combine(root, "badwork");
            Directory.CreateDirectory(badWork);
            string badZip = Path.Combine(badWork, "bad.zip");
            File.WriteAllText(badZip, "NOT_A_ZIP");
            var badPlan = new UpdatePlan
            {
                Kind = InstallKind.Portable,
                ProcessId = 999999,
                PackagePath = badZip,
                TargetDir = appDir,
                TargetExe = fakeExe,
                WorkDir = badWork,
            };
            string badScript = UpdateService.BuildUpdateScript(badPlan)
                .Replace("Start-Process -FilePath $targetExe", "$null = 'skip-launch-in-unit-test'");
            string badScriptPath = Path.Combine(badWork, "apply-bad.ps1");
            File.WriteAllText(badScriptPath, badScript, new System.Text.UTF8Encoding(true));
            RunPs($"& '{badScriptPath}'");
            Assert(File.ReadAllText(fakeExe) == "NEW_BINARY_1_1_0", "损坏压缩包不得覆盖或删除现有程序");
        }
        finally { Cleanup(root); }
    }

    private static void RunPs(string command)
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + command.Replace("\"", "\\\"") + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        string err = p.StandardError.ReadToEnd();
        p.WaitForExit(15000);
        if (p.ExitCode != 0) throw new InvalidOperationException("PS failed: " + err);
    }

    private static void DeleteGuardDesktopDirectChildOnly()
    {
        string desktop = NewTempDir();
        string outside = NewTempDir();
        try
        {
            string app = Directory.CreateDirectory(Path.Combine(desktop, "app")).FullName;
            string file = Path.Combine(desktop, "QQ.lnk");
            File.WriteAllText(file, "x");
            string folder = Directory.CreateDirectory(Path.Combine(desktop, "学习")).FullName;
            string deeper = Directory.CreateDirectory(Path.Combine(folder, "inner")).FullName;
            string outsideFile = Path.Combine(outside, "x.txt");
            File.WriteAllText(outsideFile, "x");
            string traversal = Path.Combine(desktop, "..", Path.GetFileName(outside), "x.txt");

            Assert(DesktopDeleteGuard.CanDelete(file, desktop, app), "桌面直接子文件可进入回收站");
            Assert(DesktopDeleteGuard.CanDelete(folder, desktop, app), "桌面直接子文件夹可进入回收站");
            Assert(!DesktopDeleteGuard.CanDelete(desktop, desktop, app), "桌面本身绝不显示删除");
            Assert(!DesktopDeleteGuard.CanDelete(deeper, desktop, app), "桌面文件夹内部的内容不直接显示删除");
            Assert(!DesktopDeleteGuard.CanDelete(outsideFile, desktop, app), "非桌面路径不显示删除");
            Assert(!DesktopDeleteGuard.CanDelete(traversal, desktop, app), "含 .. 的路径解析后也不允许删除");
            Assert(!DesktopDeleteGuard.CanDelete(Path.Combine(desktop, "missing"), desktop, app), "不存在的条目不显示删除");
            Assert(!DesktopDeleteGuard.CanDelete(app, desktop, app), "程序所在目录受保护");
            Assert(DesktopDeleteGuard.IsDirectChild(folder + "\\", desktop), "末尾斜杠应先归一化");
            Assert(DesktopDeleteGuard.CanDelete(file.ToUpperInvariant(), desktop.ToUpperInvariant(), app),
                "路径比较忽略大小写");
        }
        finally
        {
            Cleanup(desktop);
            Cleanup(outside);
        }
    }

    private static void DeleteGuardProtectedPaths()
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        Assert(DesktopDeleteGuard.IsProtectedPath(desktop), "桌面根目录受保护");
        Assert(DesktopDeleteGuard.IsProtectedPath(Path.GetDirectoryName(desktop)!), "桌面的祖先目录受保护");
        Assert(DesktopDeleteGuard.IsProtectedPath(windows), "Windows 目录受保护");
        Assert(DesktopDeleteGuard.IsProtectedPath(documents), "文档目录受保护");
        Assert(DesktopDeleteGuard.IsProtectedPath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)),
            "Program Files 受保护");
        Assert(DesktopDeleteGuard.IsProtectedPath(Path.GetPathRoot(desktop)!), "盘符根目录受保护");
        Assert(DesktopDeleteGuard.IsProtectedPath(AppDomain.CurrentDomain.BaseDirectory), "程序所在目录受保护");
        Assert(!DesktopDeleteGuard.IsProtectedPath(Path.Combine(desktop, "__tuckdock_not_a_real_child__")),
            "桌面直接子项不应因为父目录受保护而被整体拒绝");
    }

    private static void CollectedShortcutMapRoundTrip()
    {
        string data = NewTempDir();
        string collect = NewTempDir();
        try
        {
            string stored = Path.Combine(collect, "QQ (2).lnk");
            File.WriteAllText(stored, "x");
            string desktopPath = Path.Combine(Path.GetTempPath(), "tuckdock-desktop", "QQ.lnk");
            var map = new CollectedShortcutMap(data);
            map.Load();
            Assert(map.Record(desktopPath, stored), "首次记录桌面收纳映射");
            Assert(!map.Record(desktopPath, stored), "相同映射不重复写入");
            map.Save();

            var loaded = new CollectedShortcutMap(data);
            loaded.Load();
            Assert(loaded.Count == 1 && loaded.TryGetStored(desktopPath, out string mapped)
                && string.Equals(mapped, stored, StringComparison.OrdinalIgnoreCase), "映射应持久化");
            string? found = loaded.FindStored(desktopPath, collect);
            Assert(found != null && string.Equals(found, stored, StringComparison.OrdinalIgnoreCase),
                "按桌面路径能找到带序号的重名收纳文件");
            Assert(loaded.ForgetByStored(stored) && loaded.Count == 0, "还原后应能按收纳路径清理映射");

            string fallbackDesktop = Path.Combine(Path.GetTempPath(), "tuckdock-desktop", "Foo.url");
            string fallbackStored = Path.Combine(collect, "Foo.url");
            File.WriteAllText(fallbackStored, "x");
            string? byName = loaded.FindStored(fallbackDesktop, collect);
            Assert(byName != null && string.Equals(byName, fallbackStored, StringComparison.OrdinalIgnoreCase),
                "映射丢失时应能按收纳目录同名文件兜底识别");
            Assert(loaded.TryGetStored(fallbackDesktop, out _), "兜底识别结果应补记映射");
            Assert(loaded.FindStored(Path.Combine(Path.GetTempPath(), "tuckdock-desktop", "notes.txt"), collect) == null,
                "非快捷方式不会误判为 Collect 收纳");
        }
        finally
        {
            Cleanup(data);
            Cleanup(collect);
        }
    }

    private static void WatchDesktopSettingsRoundTrip()
    {
        string dir = NewTempDir();
        try
        {
            var prefs = new AppSettings(dir) { WatchDesktop = true, WatchFolder = "桌面新增测试" };
            prefs.Save();
            var next = new AppSettings(dir);
            next.Load();
            Assert(next.WatchDesktop, "WatchDesktop 应保存并重新加载");
            Assert(next.WatchFolder == "桌面新增测试", "WatchFolder 应保存并重新加载");
        }
        finally { Cleanup(dir); }
    }

    private static void ArchiveGuardProtectsInstalledExeAndProtectedDirs()
    {
        string root = NewTempDir();
        try
        {
            string desktop = Path.Combine(root, "Desktop");
            string install = Path.Combine(root, "Apps", "MyTool");
            Directory.CreateDirectory(desktop);
            Directory.CreateDirectory(install);
            string installedExe = Path.Combine(install, "tool.exe");
            string desktopExe = Path.Combine(desktop, "installer.exe");
            string desktopDoc = Path.Combine(desktop, "notes.txt");
            File.WriteAllText(installedExe, "x");
            File.WriteAllText(desktopExe, "x");
            File.WriteAllText(desktopDoc, "x");

            Assert(!DesktopDeleteGuard.CanArchiveSource(installedExe, false, desktop, install),
                "不得将安装目录中的 .exe 程序本体物理归档移走");
            Assert(!DesktopDeleteGuard.CanArchiveSource(desktop, true, desktop, install),
                "不得归档受保护的桌面目录本身");
            Assert(DesktopDeleteGuard.CanArchiveSource(desktopExe, false, desktop, install),
                "桌面直接子项的独立 .exe 仍可归档");
            Assert(DesktopDeleteGuard.CanArchiveSource(desktopDoc, false, desktop, install),
                "普通桌面文档允许归档");
        }
        finally { Cleanup(root); }
    }

    private sealed class MaintainableFakeTarget : IVisibilityTarget, IHiddenStateMaintainer
    {
        public string DisplayName => "模拟任务栏";
        public bool Visible = true;
        public int MaintainCount;
        public bool TryGetVisible(out bool visible) { visible = Visible; return true; }
        public bool TrySetVisible(bool visible, out string error) { Visible = visible; error = ""; return true; }
        void IHiddenStateMaintainer.MaintainHidden() => MaintainCount++;
    }

    private static void WorkAreaMaintainHiddenAndDedupFlag()
    {
        // 1. 标记文件重复 area= 去重
        string same = "area=0,0,2560,1368,2560,1440";
        Assert(TaskbarWorkArea.NeedsAreaRecord(new[] { "pid=1", "time=2026" }, same), "无 area 记录时应写入");
        Assert(!TaskbarWorkArea.NeedsAreaRecord(new[] { "pid=1", same }, same), "已有相同 area 记录时不得重复追加");
        Assert(TaskbarWorkArea.NeedsAreaRecord(new[] { "pid=1", "area=0,0,1920,1040,1920,1080" }, same), "分辨率变化时应记录新 area");

        // 2. VisibilityController 仅在接管隐藏且目标仍不可见时触发 MaintainHidden
        string dir = NewTempDir();
        try
        {
            var target = new MaintainableFakeTarget();
            var ctrl = new VisibilityController(dir, "taskbar-hidden.flag", target);

            // 未接管（可见或外部隐藏）：不得调用 MaintainHidden
            ctrl.SyncToDesired();
            target.Visible = false;
            ctrl.SyncToDesired();
            Assert(target.MaintainCount == 0, "未接管外部隐藏时不得触碰工作区");

            // 恢复可见后由 TuckDock 主动隐藏接管
            target.Visible = true;
            Assert(ctrl.SetVisible(false, out _), "接管隐藏成功");
            Assert(target.MaintainCount == 0, "首次隐藏不走 MaintainHidden");

            // 隐藏期间定时同步：目标仍隐藏 -> 调用 MaintainHidden 校验/恢复工作区
            ctrl.SyncToDesired();
            ctrl.SyncToDesired();
            Assert(target.MaintainCount == 2, "接管隐藏且窗口仍不可见时，定时同步应调用 MaintainHidden");

            // 外部把任务栏重新显示 -> 走重新隐藏路径而非 MaintainHidden
            target.Visible = true;
            ctrl.SyncToDesired();
            Assert(!target.Visible && target.MaintainCount == 2, "任务栏被外部显示时走重新隐藏分支");
        }
        finally { Cleanup(dir); }
    }

    private static void DesktopIconsNativeToggleGuard()
    {
        Assert(DesktopIconService.ShouldSendNativeToggle(currentVisible: true, desiredVisible: false),
            "当前可见且目标隐藏时应发送原生 0x7402 翻转命令");
        Assert(DesktopIconService.ShouldSendNativeToggle(currentVisible: false, desiredVisible: true),
            "当前隐藏且目标显示时应发送原生 0x7402 翻转命令");
        Assert(!DesktopIconService.ShouldSendNativeToggle(currentVisible: true, desiredVisible: true),
            "当前已可见且目标显示时绝不得重复翻转");
        Assert(!DesktopIconService.ShouldSendNativeToggle(currentVisible: false, desiredVisible: false),
            "当前已隐藏且目标隐藏时绝不得重复翻转");
    }

    private static void ShortcutAumidAndAppKey()
    {
        Assert(ShortcutExport.NormalizeAumid("4651ED44255E.47979655102CE_k6txddmbb6c52!App")
            == "aumid:4651ED44255E.47979655102CE_k6txddmbb6c52!App", "纯 AUMID 应规范化为 aumid: 键");
        Assert(ShortcutExport.NormalizeAumid(@"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App")
            == "aumid:Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "应剥离 shell:AppsFolder 前缀");
        Assert(ShortcutExport.NormalizeAumid(@"::{4234d49b-0245-4df3-b780-3893943456e1}\Foo.Bar_123!App")
            == "aumid:Foo.Bar_123!App", "应剥离 CLSID 解析前缀");
        Assert(ShortcutExport.NormalizeAumid(@"D:\steam\steam.exe") == null, "本地路径不得误判为 AUMID");
        Assert(ShortcutExport.NormalizeAumid(@"\\server\share\app!1.exe") == null, "UNC 路径不得误判为 AUMID");
        Assert(ShortcutExport.NormalizeAumid("PlainName") == null, "不含叹号的名称不得误判为 AUMID");

        Assert(ShortcutExport.IsAppKey(@"D:\steam\Steam.exe"), ".exe 应识别为应用键");
        Assert(ShortcutExport.IsAppKey("aumid:Foo_123!App"), "aumid: 应识别为应用键");
        Assert(!ShortcutExport.IsAppKey(@"C:\Users\demo\notes.txt"), "普通文档不是应用键");
        Assert(!ShortcutExport.IsAppKey(@"C:\Users\demo\App.lnk"), "未解析的快捷方式不是应用键");
    }

    private static void AppWindowSameInstallTreeAndMatching()
    {
        Assert(ShortcutExport.IsSameInstallTree(@"D:\steam\steam.exe", @"D:\steam\bin\cef\cef.win64\steamwebhelper.exe"),
            "Steam 子目录渲染进程应归并到 Steam.exe");
        Assert(ShortcutExport.IsSameInstallTree(@"C:\Program Files\MyApp\Launcher.exe", @"C:\Program Files\MyApp\app\Worker.exe"),
            "独立程序安装目录下的子进程应归并到主程序");
        Assert(!ShortcutExport.IsSameInstallTree(@"C:\Program Files\VSCode\Code.exe", @"C:\Program Files\Google\Chrome\chrome.exe"),
            "跨目录拉起的其他程序绝不得误合并");
        Assert(!ShortcutExport.IsSameInstallTree(@"C:\Windows\explorer.exe", @"C:\Windows\notepad.exe"),
            "系统外壳进程绝不得误合并子程序");
        Assert(!ShortcutExport.IsSameInstallTree(@"C:\Windows\System32\cmd.exe", @"D:\steam\steam.exe"),
            "命令行宿主绝不得误合并");
        Assert(!ShortcutExport.IsSameInstallTree(@"D:\launcher.exe", @"D:\steam\steam.exe"),
            "盘符根目录下的可执行文件绝不得误合并");
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Assert(!ShortcutExport.IsSameInstallTree(Path.Combine(desktop, "A.exe"), Path.Combine(desktop, "B.exe")),
            "桌面公共目录中的不同程序绝不得误合并");

        var parents = new Dictionary<int, int> { [300] = 200, [200] = 100, [100] = 50 };
        var paths = new Dictionary<int, string?>
        {
            [50] = @"C:\Windows\explorer.exe",
            [100] = @"D:\steam\steam.exe",
            [200] = @"D:\steam\bin\helper.exe",
            [300] = @"D:\steam\bin\cef\cef.win64\steamwebhelper.exe",
        };
        string owner = ShortcutExport.ResolveOwnerPath(300, paths[300]!,
            pid => parents.TryGetValue(pid, out int p) ? p : 0,
            pid => paths.TryGetValue(pid, out string? ex) ? ex : null);
        Assert(owner.Equals(@"D:\steam\steam.exe", StringComparison.OrdinalIgnoreCase),
            "多层同目录父子进程应归并到最高一层同树主程序：" + owner);

        Assert(ShortcutExport.MatchesAppKey(@"D:\steam\Steam.exe", paths[300]!, owner, ""),
            "Steam 窗口应匹配固定项 Steam.exe");
        Assert(ShortcutExport.MatchesAppKey(paths[300]!, paths[300]!, owner, ""),
            "Steam 窗口仍应匹配自身路径");
        Assert(!ShortcutExport.MatchesAppKey(@"D:\other\app.exe", paths[300]!, owner, ""),
            "不得匹配无关程序");

        string storeExe = @"C:\Program Files\WindowsApps\4651ED44255E.47979655102CE_3.4.0.0_x64__k6txddmbb6c52\Steam++.exe";
        string storeAumid = "4651ED44255E.47979655102CE_k6txddmbb6c52!App";
        Assert(ShortcutExport.MatchesAppKey("aumid:4651ED44255E.47979655102CE_k6txddmbb6c52!app", storeExe, "", storeAumid),
            "商店应用窗口应按 AUMID 匹配（忽略大小写）");
        Assert(!ShortcutExport.MatchesAppKey("aumid:Other!App", storeExe, "", storeAumid),
            "不同 AUMID 不得误匹配");
    }

    private static void BackdropOptInAndWindowOverlap()
    {
        string dir = NewTempDir();
        try
        {
            var prefs = new AppSettings(dir);
            Assert(!prefs.WindowBackdrop, "覆盖窗口胶囊底板默认必须关闭");

            var offDesktop = AppSettings.ResolveBackdrop(0, false, false, false);
            Assert(offDesktop == (0, false, false), "开关关闭且在桌面时保持原透明度");
            var offWindow = AppSettings.ResolveBackdrop(0, false, false, true);
            Assert(offWindow == (0, false, false), "开关关闭且覆盖窗口时仍完全保持原样");

            var onDesktop = AppSettings.ResolveBackdrop(0, false, true, false);
            Assert(onDesktop == (0, false, false), "开关开启但在纯桌面时仍尊重用户透明设置");
            var onWindowLow = AppSettings.ResolveBackdrop(0, false, true, true);
            Assert(onWindowLow.Alpha >= 78 && onWindowLow.Glass && onWindowLow.Enhanced,
                "开关开启且覆盖窗口时自动叠加高辨识度磨砂胶囊");
            var onWindowHigh = AppSettings.ResolveBackdrop(92, true, true, true);
            Assert(onWindowHigh == (92, true, true), "用户原本不透明度高于保底值时保留更高值");

            prefs.WindowBackdrop = true;
            prefs.Save();
            var reloaded = new AppSettings(dir);
            reloaded.Load();
            Assert(reloaded.WindowBackdrop, "WindowBackdrop=1 应正确持久化并读回");

            reloaded.ResetAppearance();
            Assert(!reloaded.WindowBackdrop, "恢复默认外观应关闭 WindowBackdrop");
        }
        finally { Cleanup(dir); }
    }

    private static void AvoidanceIgnoresClickThroughOverlays()
    {
        Assert(DockAvoidance.IsIgnoredOverlay(0x280028, false, 255),
            "屏幕共享边框等 WS_EX_TRANSPARENT 穿透覆盖层不得算作遮挡窗口");
        Assert(DockAvoidance.IsIgnoredOverlay(0x80, false, 255),
            "WS_EX_TOOLWINDOW 工具窗不得算作遮挡窗口");
        Assert(DockAvoidance.IsIgnoredOverlay(0x80000, true, 0),
            "整窗 0 透明度的隐形分层窗不得算作遮挡窗口");
        Assert(!DockAvoidance.IsIgnoredOverlay(0x80000, true, 220),
            "正常可见的半透明/实体分层窗口应保留遮挡判定");
        Assert(!DockAvoidance.IsIgnoredOverlay(0x200100, false, 255),
            "普通应用窗口（如浏览器/IDE）应保留遮挡判定");
    }

    private static void CatalogSearchHidesMissingDuplicateAndDemotesMissing()
    {
        var mine = new List<DockItem>
        {
            new() { Name = "崩坏：星穹铁道", Path = @"C:\missing\hsr_old.lnk", IsMissing = true },
            new() { Name = "崩坏旧工具", Path = @"C:\missing\old_tool.lnk", IsMissing = true },
            new() { Name = "游戏组", Children = new List<DockItem> { new() { Name = "崩坏测试", Path = @"C:\missing\nested.lnk", IsMissing = true } } },
        };
        var source = new List<ScanEntry>
        {
            new() { Name = "崩坏：星穹铁道", Path = @"C:\StartMenu\hsr.lnk", Category = ScanCategory.Recommended },
        };

        var results = AppCatalog.SearchCombined(mine, source, "崩坏", includeAuxiliary: false);
        Assert(results.Count == 3, "同名失效项应被有效项隐藏，保留 1 个有效项与 2 个不同名失效项：" + results.Count);
        Assert(!results[0].IsMissing && results[0].Path == @"C:\StartMenu\hsr.lnk",
            "有效项必须排在第一位，不得被失效灰项抢占首项");
        Assert(results[1].IsMissing && results[2].IsMissing,
            "无同名替代的失效项应降权排在所有有效项之后");

        int removed = AppCatalog.RemoveMissing(mine);
        Assert(removed == 3, "RemoveMissing 应清理全部 3 个失效叶子（含嵌套分组内）");
        Assert(mine.Count == 1 && mine[0].IsGroup && mine[0].Children!.Count == 0,
            "清理失效项不删除已有分组壳");
    }

    private static void DragDropRelocateFromFolderToRoot()
    {
        var game = new DockItem { Name = "崩坏：星穹铁道", Path = @"C:\Desktop\hsr.lnk" };
        var watchFolder = new DockItem { Name = "桌面新增", Children = new List<DockItem> { game } };
        var other = new DockItem { Name = "Edge", Path = "msedge.exe" };
        var root = new List<DockItem> { watchFolder, other };

        // 从子文件夹智能移位到主栏末尾：不应重复且应出现在主栏顶层
        bool moved = DockTree.Move(watchFolder.Children!, game, root, root.Count, null, "分组");
        Assert(moved, "应允许把已收录进文件夹的条目直接移到主栏");
        Assert(root.Count == 3 && root[2] == game, "移位后条目应位于主栏末尾");
        Assert(watchFolder.Children!.Count == 0, "原文件夹中不再重复保留该条目");
        Assert(DockTree.Leaves(root).Count(i => i.Path == game.Path) == 1, "整棵树内不产生重复固定项");
    }

    private static void WindowSyncEventFilterAndStrategy1()
    {
        var hwnd = new IntPtr(0x1234);
        Assert(!WindowSyncPolicy.ShouldNotifyWindowEvent(WindowSyncPolicy.EventObjectShow, IntPtr.Zero, 0, 0, false, false),
            "空句柄不应触发刷新");
        Assert(WindowSyncPolicy.ShouldNotifyWindowEvent(WindowSyncPolicy.EventSystemForeground, hwnd, 0, 0, false, false),
            "前台切换应触发刷新");
        Assert(WindowSyncPolicy.ShouldNotifyWindowEvent(WindowSyncPolicy.EventObjectShow, hwnd, 0, 0, false, false),
            "顶层应用窗口显示应触发刷新");
        Assert(WindowSyncPolicy.ShouldNotifyWindowEvent(WindowSyncPolicy.EventObjectHide, hwnd, 0, 0, false, false),
            "顶层应用窗口隐藏应触发刷新");
        Assert(WindowSyncPolicy.ShouldNotifyWindowEvent(WindowSyncPolicy.EventObjectDestroy, hwnd, 0, 0, true, true),
            "顶层窗口销毁事件（idObject=0/idChild=0）应触发刷新");
        Assert(!WindowSyncPolicy.ShouldNotifyWindowEvent(WindowSyncPolicy.EventObjectDestroy, hwnd, -4, 0, false, false),
            "非顶层对象（如子控件/光标 idObject!=0）不得触发刷新");
        Assert(!WindowSyncPolicy.ShouldNotifyWindowEvent(WindowSyncPolicy.EventObjectShow, hwnd, 0, 1, false, false),
            "子元素（idChild!=0）不得触发刷新");
        Assert(!WindowSyncPolicy.ShouldNotifyWindowEvent(WindowSyncPolicy.EventObjectShow, hwnd, 0, 0, true, false),
            "子窗口或附属弹窗显示不得触发刷新");
        Assert(!WindowSyncPolicy.ShouldNotifyWindowEvent(WindowSyncPolicy.EventObjectHide, hwnd, 0, 0, false, true),
            "ToolWindow 悬浮工具窗隐藏不得触发刷新");

        // 策略 1：悬停决策
        Assert(WindowSyncPolicy.DecideHoverSync(hovering: false, explicitClose: false, preview: false, sameLayoutAndUnpinned: false) == HoverSyncAction.Full,
            "鼠标不在 Dock 上时直接全量刷新");
        Assert(WindowSyncPolicy.DecideHoverSync(hovering: false, explicitClose: false, preview: false, sameLayoutAndUnpinned: true) == HoverSyncAction.DotsOnly,
            "仅固定项小白点变化时原地更新，避免整栏重建");
        Assert(WindowSyncPolicy.DecideHoverSync(hovering: true, explicitClose: true, preview: false, sameLayoutAndUnpinned: false) == HoverSyncAction.Full,
            "悬停期间主动从 Dock 右键关闭窗口应立即移除图标");
        Assert(WindowSyncPolicy.DecideHoverSync(hovering: true, explicitClose: false, preview: false, sameLayoutAndUnpinned: true) == HoverSyncAction.DotsOnly,
            "悬停期间仅固定项小白点变化应直接原地更新");
        Assert(WindowSyncPolicy.DecideHoverSync(hovering: true, explicitClose: false, preview: false, sameLayoutAndUnpinned: false) == HoverSyncAction.Defer,
            "悬停期间外部运行区增删应延后至指针离开，防止图标移位点偏");
        Assert(WindowSyncPolicy.DecideHoverSync(hovering: true, explicitClose: false, preview: true, sameLayoutAndUnpinned: true) == HoverSyncAction.Defer,
            "预览模式下悬停继续延后后台 Tick，保持探针行为一致");
    }

    private static void DockTransitionSlotWidthAndCurves()
    {
        // 全为 1.0 时宽度必须与传统 N*(size+gap)-gap 严格一致
        Assert(Math.Abs(DockTransitionMath.PanelWidth(new[] { 1.0, 1.0, 1.0 }, 50, 8) - 166) < 0.001,
            "3 个完整槽位宽度应精确为 166");
        Assert(Math.Abs(DockTransitionMath.PanelWidth(new[] { 1.0 }, 50, 8) - 50) < 0.001,
            "单槽位宽度应精确为 50");
        Assert(DockTransitionMath.PanelWidth(Array.Empty<double>(), 50, 8) == 0,
            "空列表宽度应为 0");
        // 一个槽位从 1 收到 0 时总宽应单调平滑收缩至 2 个槽位宽度 (108)
        double wFull = DockTransitionMath.PanelWidth(new[] { 1.0, 1.0, 1.0 }, 50, 8);
        double wMid = DockTransitionMath.PanelWidth(new[] { 1.0, 0.5, 1.0 }, 50, 8);
        double wZero = DockTransitionMath.PanelWidth(new[] { 1.0, 0.0, 1.0 }, 50, 8);
        Assert(wFull > wMid && wMid > wZero && Math.Abs(wZero - 108) < 0.001,
            $"槽位收拢宽度应平滑单调递减：{wFull} -> {wMid} -> {wZero}");

        // 退场曲线边界与阶段：先淡出缩小，随后槽位平滑收拢归零
        var ex0 = DockTransitionMath.EvalExit(0, 1.0, 1.0);
        var exMid = DockTransitionMath.EvalExit(0.5, 1.0, 1.0);
        var ex1 = DockTransitionMath.EvalExit(1.0, 1.0, 1.0);
        Assert(ex0.Slot == 1.0 && ex0.Scale == 1.0 && ex0.Opacity == 1.0, "退场起点应保持原状");
        Assert(exMid.Opacity < 0.15 && exMid.Slot > 0.1 && exMid.Slot < 0.9, "退场中段图标已大幅淡出且槽位正在平滑收拢");
        Assert(ex1.Slot == 0 && ex1.Opacity == 0 && Math.Abs(ex1.Scale - 0.35) < 0.001, "退场终点槽位与透明度归零");

        // 入场曲线边界与阶段：先腾出槽位，随后图标柔和放大淡入
        var en0 = DockTransitionMath.EvalEnter(0, 0.0, 0.45);
        var enMid = DockTransitionMath.EvalEnter(0.5, 0.0, 0.45);
        var en1 = DockTransitionMath.EvalEnter(1.0, 0.0, 0.45);
        Assert(en0.Slot == 0 && en0.Opacity == 0 && Math.Abs(en0.Scale - 0.45) < 0.001, "入场起点槽位和透明度应为 0");
        Assert(enMid.Slot > 0.7 && enMid.Opacity > 0 && enMid.Opacity < 0.45, "入场中段先腾槽位再柔和淡入");
        Assert(Math.Abs(en1.Slot - 1.0) < 0.001 && Math.Abs(en1.Scale - 1.0) < 0.001 && Math.Abs(en1.Opacity - 0.45) < 0.001,
            "入场终点应精确还原失效项/正常项的目标不透明度");

        // 重排滑移曲线
        Assert(Math.Abs(DockTransitionMath.EvalSlide(0, 100) - 100) < 0.001, "滑移起点应等于旧偏移");
        Assert(DockTransitionMath.EvalSlide(0.5, 100) < 20, "EaseOutCubic 中段已平滑减速接近终点");
        Assert(Math.Abs(DockTransitionMath.EvalSlide(1.0, 100)) < 0.001, "滑移终点归零");
    }

    private static void RunningOrderStableAppendAndReopen()
    {
        var order = WindowSyncPolicy.StabilizeRunningOrder(Array.Empty<string>(), new[] { @"C:\A.exe", @"C:\B.exe" });
        Assert(string.Join("|", order) == @"C:\A.exe|C:\B.exe", "初始顺序应保留");

        // 切窗导致 EnumWindows Z 序翻转，顺序必须纹丝不动
        order = WindowSyncPolicy.StabilizeRunningOrder(order, new[] { @"c:\b.exe", @"C:\a.exe" });
        Assert(string.Join("|", order) == @"C:\A.exe|C:\B.exe", "切换前台不得打乱已有运行区顺序（忽略大小写）");

        // 新打开的应用在 EnumWindows 最前出现，也必须稳定追加到最右侧
        order = WindowSyncPolicy.StabilizeRunningOrder(order, new[] { @"C:\C.exe", @"C:\B.exe", @"C:\A.exe" });
        Assert(string.Join("|", order) == @"C:\A.exe|C:\B.exe|C:\C.exe", "新打开应用应稳定追加到最右侧");

        // 中间应用关闭后，剩余应用保持原相对顺序；再次打开则追加到末尾
        order = WindowSyncPolicy.StabilizeRunningOrder(order, new[] { @"C:\C.exe", @"C:\A.exe" });
        Assert(string.Join("|", order) == @"C:\A.exe|C:\C.exe", "关闭中间应用后剩余顺序稳定");
        order = WindowSyncPolicy.StabilizeRunningOrder(order, new[] { @"C:\B.exe", @"C:\C.exe", @"C:\A.exe" });
        Assert(string.Join("|", order) == @"C:\A.exe|C:\C.exe|C:\B.exe", "重新打开的应用应追加到末尾");
    }

    private static void VersionedLauncherSameNameMatching()
    {
        // 外层启动器壳退出后（ownerPath 为空），同独立安装目录下版本化子目录中的同名主程序应稳定归并。
        const string outerWeixin = @"C:\Program Files\Tencent\Weixin\Weixin.exe";
        const string innerWeixin = @"C:\Program Files\Tencent\Weixin\4.0.3.22\Weixin.exe";
        Assert(ShortcutExport.MatchesAppKey(outerWeixin, innerWeixin, "", ""),
            "外层启动器退出后应仍能匹配子目录同名主程序");
        Assert(ShortcutExport.MatchesAppKey(innerWeixin, outerWeixin, "", ""),
            "固定版本子目录主程序也应兼容外层同名路径");

        // 同非公共目录但可执行文件名不同（如用户自建 D:\Tools 下的两个独立软件）绝不得误合并。
        Assert(!ShortcutExport.MatchesAppKey(@"D:\Tools\7zFM.exe", @"D:\Tools\Sub\other.exe", "", ""),
            "不同可执行文件名在无父进程归属时绝不得误合并");

        // 公共目录（桌面/根目录）即使同名也绝不得跨目录误合并。
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Assert(!ShortcutExport.MatchesAppKey(Path.Combine(desktop, "Weixin.exe"), Path.Combine(desktop, "Sub", "Weixin.exe"), "", ""),
            "公共桌面目录即使同名也绝不得误合并");
    }

    private static void FlashTrackerMarkMatchAndClear()
    {
        Assert(FlashTracker.IsFlashShellEvent(new IntPtr(0x8006)), "HSHELL_FLASH (0x8006) 应识别为闪烁事件");
        Assert(!FlashTracker.IsFlashShellEvent(new IntPtr(0x0006)), "普通 HSHELL_REDRAW (0x0006) 不应误判为闪烁");
        Assert(!FlashTracker.IsFlashShellEvent(new IntPtr(0x0004)), "窗口激活事件不应误判为闪烁");

        var tracker = new FlashTracker();
        var hWeixin = new IntPtr(0x101);
        var hStore = new IntPtr(0x202);
        var hOther = new IntPtr(0x303);
        const string outerWeixin = @"C:\Program Files\Tencent\Weixin\Weixin.exe";
        const string innerWeixin = @"C:\Program Files\Tencent\Weixin\4.0.3.22\Weixin.exe";

        // 前台窗口不得记入闪烁提醒
        Assert(!tracker.MarkFlashing(hWeixin, hWeixin, innerWeixin, "", ""), "已在前台的窗口不应标记闪烁");
        Assert(tracker.Count == 0, "忽略前台窗口后集合仍为空");

        // 后台微信（版本化子目录）闪烁 -> 固定在 Dock 的外层启动器键应命中提醒
        Assert(tracker.MarkFlashing(hWeixin, hOther, innerWeixin, "", ""), "首次标记后台窗口应返回 true");
        Assert(!tracker.MarkFlashing(hWeixin, hOther, innerWeixin, "", ""), "重复闪烁同一窗口应幂等返回 false");
        Assert(tracker.IsFlashingKey(outerWeixin), "外层 Weixin.exe 固定项应命中版本化子目录闪烁状态");
        Assert(tracker.IsFlashingKey(innerWeixin), "内层路径本身也应命中闪烁状态");
        Assert(!tracker.IsFlashingKey(@"C:\Windows\notepad.exe"), "无关应用不应误亮提醒");

        // 商店应用按 AUMID 匹配
        Assert(tracker.MarkFlashing(hStore, hOther, @"C:\Program Files\WindowsApps\App\Chat.exe", "", "Vendor.Chat_abc!App"),
            "商店应用窗口应能登记闪烁");
        Assert(tracker.IsFlashingKey("aumid:vendor.chat_abc!app"), "AUMID 匹配应忽略大小写");

        // 切入前台或关闭窗口时 Prune 自动清理
        Assert(tracker.Prune(h => h != hStore, hWeixin), "窗口切入前台或不可见后应被 Prune 清除");
        Assert(tracker.Count == 0 && !tracker.IsFlashingKey(outerWeixin) && !tracker.IsFlashingKey("aumid:vendor.chat_abc!app"),
            "Prune 清理后所有闪烁标记应归零");

        // ClearHandle / ClearMatching 精确清除
        Assert(tracker.MarkFlashing(hWeixin, hOther, innerWeixin, "", ""), "重新标记微信闪烁");
        Assert(tracker.MarkFlashing(hStore, hOther, @"C:\Apps\QQ\QQ.exe", "", ""), "标记 QQ 闪烁");
        Assert(tracker.ClearMatching(outerWeixin) && !tracker.IsFlashingKey(outerWeixin) && tracker.Contains(hStore),
            "ClearMatching 应仅清除匹配应用的闪烁，不影响其他应用");
        Assert(tracker.ClearHandle(hStore) && tracker.Count == 0, "ClearHandle 应精确移除指定句柄");
    }

    private static void MessageAlertSettingsAndPolicy()
    {
        // 1. 设置项默认值与持久化读写
        string dir = NewTempDir();
        try
        {
            var defaults = new AppSettings(dir);
            Assert(defaults.MessageAlert && defaults.MessagePeek && defaults.MessageEdgeGlow,
                "新消息提醒三项开关默认应全部开启");

            // 兼容老版本 settings.txt（未含新键时仍保持默认开启）
            File.WriteAllText(defaults.FilePath, "SettingsVersion=1\nSize=48\nSettingsEnd=1\n");
            var legacy = new AppSettings(dir);
            legacy.Load();
            Assert(legacy.MessageAlert && legacy.MessagePeek && legacy.MessageEdgeGlow,
                "升级加载旧配置文件时新消息开关应保持默认开启");

            legacy.MessagePeek = false;
            legacy.MessageEdgeGlow = false;
            legacy.Save();
            var reloaded = new AppSettings(dir);
            reloaded.Load();
            Assert(reloaded.MessageAlert && !reloaded.MessagePeek && !reloaded.MessageEdgeGlow,
                "关闭探头与底边光条后应正确保存并读回");

            reloaded.MessageAlert = false;
            reloaded.Save();
            var off = new AppSettings(dir);
            off.Load();
            Assert(!off.MessageAlert, "总开关关闭应正确持久化");
        }
        finally { Cleanup(dir); }

        // 2. 隐藏态探头策略（含全屏抑制与开关联动）
        Assert(FlashAlertPolicy.ShouldPeekOnMessage(alertEnabled: true, peekEnabled: true, autoHideEnabled: true, dockExpanded: false, fullScreen: false),
            "自动隐藏且非全屏时来消息应触发探头");
        Assert(!FlashAlertPolicy.ShouldPeekOnMessage(alertEnabled: true, peekEnabled: true, autoHideEnabled: true, dockExpanded: false, fullScreen: true),
            "全屏游戏或全屏视频时不得触发探头打扰");
        Assert(!FlashAlertPolicy.ShouldPeekOnMessage(alertEnabled: true, peekEnabled: true, autoHideEnabled: true, dockExpanded: true, fullScreen: false),
            "Dock 已展开时无需探头");
        Assert(!FlashAlertPolicy.ShouldPeekOnMessage(alertEnabled: false, peekEnabled: true, autoHideEnabled: true, dockExpanded: false, fullScreen: false),
            "总开关关闭时不得探头");
        Assert(!FlashAlertPolicy.ShouldPeekOnMessage(alertEnabled: true, peekEnabled: false, autoHideEnabled: true, dockExpanded: false, fullScreen: false),
            "探头开关关闭时不得探头");

        // 3. 底边呼吸光条策略（仅隐藏且有未读且非全屏时点亮）
        Assert(FlashAlertPolicy.ShouldShowEdgeGlow(alertEnabled: true, edgeGlowEnabled: true, hasFlashing: true, dockVisibleOrExpanded: false, fullScreen: false),
            "隐藏且有未读消息且非全屏时应显示底边呼吸光条");
        Assert(!FlashAlertPolicy.ShouldShowEdgeGlow(alertEnabled: true, edgeGlowEnabled: true, hasFlashing: true, dockVisibleOrExpanded: true, fullScreen: false),
            "Dock 展开或可见时不得显示底边光条");
        Assert(!FlashAlertPolicy.ShouldShowEdgeGlow(alertEnabled: true, edgeGlowEnabled: true, hasFlashing: true, dockVisibleOrExpanded: false, fullScreen: true),
            "全屏时不得显示底边光条");
        Assert(!FlashAlertPolicy.ShouldShowEdgeGlow(alertEnabled: true, edgeGlowEnabled: false, hasFlashing: true, dockVisibleOrExpanded: false, fullScreen: false),
            "光条开关关闭时不得显示");
        Assert(!FlashAlertPolicy.ShouldShowEdgeGlow(alertEnabled: true, edgeGlowEnabled: true, hasFlashing: false, dockVisibleOrExpanded: false, fullScreen: false),
            "无未读闪烁时不得显示底边光条");

        // 4. 探头存续判定与到期后即时收起
        Assert(FlashAlertPolicy.ShouldKeepPeekAlive(nowMs: 1000, peekUntilMs: 3000, fullScreen: false, manualCollapsed: false, hasFlashing: true),
            "探头时长内且仍有未读时保持展开");
        Assert(!FlashAlertPolicy.ShouldKeepPeekAlive(nowMs: 3000, peekUntilMs: 3000, fullScreen: false, manualCollapsed: false, hasFlashing: true),
            "探头时间一到应结束探头");
        Assert(!FlashAlertPolicy.ShouldKeepPeekAlive(nowMs: 1500, peekUntilMs: 3000, fullScreen: false, manualCollapsed: false, hasFlashing: false),
            "探头期间消息已查看则提前结束探头");
        Assert(!FlashAlertPolicy.ShouldKeepPeekAlive(nowMs: 1500, peekUntilMs: 3000, fullScreen: true, manualCollapsed: false, hasFlashing: true),
            "探头期间切入全屏应立即结束探头");

        var avoid = new DockAvoidance();
        avoid.Reset(1000);
        Assert(avoid.Show(1500, expanded: true, edge: false, over: false, busy: false, shouldHide: true, fullScreen: false, delay: 1500),
            "正常延迟期内保持展开");
        avoid.Expire(2600, 1500);
        Assert(!avoid.Show(2600, expanded: true, edge: false, over: false, busy: false, shouldHide: true, fullScreen: false, delay: 1500),
            "探头到期调用 Expire 后应立即进入收起，不再叠加额外 IdleMs");
    }

    private static void MultiWindowRestoreMaximizeAndBatch()
    {
        // 1. 最大化窗口还原命令判定
        Assert(WindowSyncPolicy.RestoreShowCommand(NativeMethods.WPF_RESTORETOMAXIMIZED) == NativeMethods.SW_SHOWMAXIMIZED,
            "带 WPF_RESTORETOMAXIMIZED 标志的最小化窗应返回 SW_SHOWMAXIMIZED(3)，避免还原退化为窗口模式");
        Assert(WindowSyncPolicy.RestoreShowCommand(0) == NativeMethods.SW_RESTORE,
            "普通最小化窗应返回 SW_RESTORE(9)");

        // 2. 多窗口对称一键收起/还原批次追踪
        var tracker = new MinimizedBatchTracker();
        var hA = new IntPtr(0x1001);
        var hB = new IntPtr(0x1002);
        var hC = new IntPtr(0x1003);
        const string chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";

        // A、B 原本可见被一起最小化（B 是前台），C 原本就手动最小化未入批
        tracker.Record(chrome, new[] { hA, hB }, hB);
        var consumed = tracker.ConsumeForRestore(chrome, new[] { (hA, true), (hB, true), (hC, true) });
        Assert(consumed != null && consumed.Value.OrderedHandles.Count == 2
            && consumed.Value.OrderedHandles[0] == hA && consumed.Value.OrderedHandles[1] == hB
            && consumed.Value.Primary == hB,
            "再次点击应仅对称还原刚收起的 A 与 B（不含原本就最小化的 C），且把原前台 B 排最后置顶");
        Assert(tracker.ConsumeForRestore(chrome, new[] { (hA, true), (hB, true) }) == null,
            "批次消费一次后不应重复触发");

        // 中途若有闪烁窗口，优先把闪烁窗口排在主位置顶，同时还原整批
        tracker.Record(chrome, new[] { hA, hB }, hB);
        var flashBatch = tracker.ConsumeForRestore(chrome, new[] { (hA, true), (hB, true) }, preferredPrimary: hA);
        Assert(flashBatch != null && flashBatch.Value.Primary == hA && flashBatch.Value.OrderedHandles.Last() == hA,
            "有闪烁窗时应把闪烁窗置顶且不丢失同批另一窗口");

        // 若中途用户已手动还原其中一个窗口，则不触发批量还原
        tracker.Record(chrome, new[] { hA, hB }, hB);
        Assert(tracker.ConsumeForRestore(chrome, new[] { (hA, false), (hB, true) }) == null,
            "已有未最小化窗口时不应触发批量还原");

        // 批次中只剩 1 个存活窗口时回退单窗激活
        tracker.Record(chrome, new[] { hA, hB }, hB);
        Assert(tracker.ConsumeForRestore(chrome, new[] { (hB, true) }) == null,
            "批次内只剩单个存活窗时回退常规激活");
    }

    private static void DockDragSlotMathAndReorder()
    {
        // 1. 实时横向拖动槽位计算（起点=100, 槽距=52, 4个图标）
        Assert(DockDragMath.ComputeSlotIndex(60, 100, 52, 4) == 0, "左越界应钳位到 0");
        Assert(DockDragMath.ComputeSlotIndex(125, 100, 52, 4) == 0, "首槽内应命中 0");
        Assert(DockDragMath.ComputeSlotIndex(165, 100, 52, 4) == 1, "第二槽应命中 1");
        Assert(DockDragMath.ComputeSlotIndex(265, 100, 52, 4) == 3, "末槽应命中 3");
        Assert(DockDragMath.ComputeSlotIndex(450, 100, 52, 4) == 3, "右越界应钳位到末位");

        // 2. 缝隙精确插入计算（避免落入 8px 缝隙被甩到末尾）
        var bounds = new (double Left, double Width)[] { (100, 44), (152, 44), (204, 44) };
        Assert(DockDragMath.NearestInsertIndex(110, bounds) == 0, "首图标左半部插入索引为 0");
        Assert(DockDragMath.NearestInsertIndex(148, bounds) == 1, "第 1 与第 2 图标之间的 8px 缝隙应插入到索引 1（绝不甩到末尾）");
        Assert(DockDragMath.NearestInsertIndex(200, bounds) == 2, "第 2 与第 3 图标之间的 8px 缝隙应插入到索引 2");
        Assert(DockDragMath.NearestInsertIndex(240, bounds) == 3, "末图标右半部插入到末尾 3");

        // 3. 原地重排与垂直拉离主栏交接判定
        var list = new List<string> { "A", "B", "C", "D" };
        Assert(DockDragMath.ReorderInPlace(list, 3, 1) && string.Join(",", list) == "A,D,B,C", "右向左重排顺序正确");
        Assert(DockDragMath.ReorderInPlace(list, 0, 2) && string.Join(",", list) == "D,B,A,C", "左向右重排顺序正确");
        Assert(!DockDragMath.ReorderInPlace(list, 1, 1), "同槽位移动应返回 false");
        Assert(!DockDragMath.ShouldHandoffExternal(20, 0, 44), "主栏高度内拖动保持横向跟手重排");
        Assert(DockDragMath.ShouldHandoffExternal(-55, 0, 44), "向上大幅拉出主栏应交接外部导出");
        Assert(DockDragMath.ShouldHandoffExternal(100, 0, 44), "向下大幅拉出主栏应交接外部导出");
    }
}
