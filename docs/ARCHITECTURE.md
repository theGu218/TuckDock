# 源码导航

项目使用 C# 12、WPF 和 .NET Framework 4.8（构建使用 .NET SDK 10），界面由 C# 代码直接创建，零第三方运行依赖；通知区域图标使用 WinForms 的 `NotifyIcon`。

## 按问题找入口

| 要查什么 | 从哪里开始 | 继续看哪里 |
| --- | --- | --- |
| 双击启动、单实例、正常退出 | [Program.cs](../src/Program.cs) | [AppHost.cs](../src/AppHost.cs) 创建窗口、托盘并处理启动恢复 |
| 主栏布局与状态区 | [DockWindow.cs](../src/Views/DockWindow.cs) | [DockPanel.cs](../src/Views/DockPanel.cs) 排列入口，[StatusWindow.cs](../src/Views/StatusWindow.cs) 管理状态区 |
| 应用中心（双页签） | [AppCenterWindow.cs](../src/Views/AppCenterWindow.cs) | [AppCatalog](../src/Models/AppCatalog.cs) 管理清单、跨源目标去重与搜索，[ProgramShortcuts](../src/Services/ProgramShortcuts.cs) 扫描开始菜单、过滤杂项与大类聚合，[DockWindow.Pins.cs](../src/Views/DockWindow.Pins.cs) 对接主栏 |
| 自动收纳与左移让位 | [DockLayout.cs](../src/Services/DockLayout.cs) | [ArrangeApps](../src/Views/DockWindow.System.cs) 按优先级挑选留存项并渲染 2×2 叠放图标 `+N`，[AutoHideController](../src/Views/AutoHideController.cs) 计算居中/左移位置 |
| 多窗口预览、新消息提醒与事件监听 | [DockWindow.Preview.cs](../src/Views/DockWindow.Preview.cs) | [ForegroundTracker](../src/Services/ForegroundTracker.cs) 监听前台与顶层窗口事件，[WindowHistory](../src/Services/WindowHistory.cs) 负责选择、悬停同步、多窗对称还原批次（`MinimizedBatchTracker`）、拖动槽位数学（`DockDragMath`）、闪烁追踪（`FlashTracker`）与隐藏态提醒策略（`FlashAlertPolicy`），[EdgeAlertWindow](../src/Views/EdgeAlertWindow.cs) 渲染隐藏态底边穿透呼吸光条，[WindowPreview](../src/Views/WindowPreview.cs) 管理卡片与 [DWM 注册](../src/Services/WindowThumbnail.cs) |
| 悬停、收放、过渡动效与避让 | [HoverMotion.cs](../src/Views/HoverMotion.cs) | [DockMotion.cs](../src/Views/DockMotion.cs)、[DockTileTransition.cs](../src/Views/DockTileTransition.cs)、[AutoHideController.cs](../src/Views/AutoHideController.cs) 与 [DockAvoidance.cs](../src/Services/DockAvoidance.cs) |
| 启动、窗口合并与切换 | [DockWindow.System.cs](../src/Views/DockWindow.System.cs) | [ShortcutExport.cs](../src/Services/ShortcutExport.cs) 解析目标与无害来源参数，[ShellActions.cs](../src/Services/ShellActions.cs) 枚举窗口，[LaunchCoordinator.cs](../src/Services/LaunchCoordinator.cs) 协调动作，[ItemLauncher.cs](../src/Services/ItemLauncher.cs) 启动 |
| 拖动、分组与恢复 | [DockWindow.Drag.cs](../src/Views/DockWindow.Drag.cs) | 主栏固定/运行区实时跟手左右拖动（`LiveDragState`）与外部交接，[DockTree.cs](../src/Models/DockTree.cs) 处理层级，[ShortcutStore.cs](../src/Services/ShortcutStore.cs) 处理文件移动，[DockWindow.Pins.cs](../src/Views/DockWindow.Pins.cs) 恢复固定项 |
| 设置窗口与玻璃皮肤 | [SettingsWindow.cs](../src/Views/SettingsWindow.cs) | [SettingsTheme.cs](../src/Views/SettingsTheme.cs) 双 Skin（浅色门面供应用中心 / 玻璃供设置窗）集中手写控件模板，[AccentMath.cs](../src/Services/AccentMath.cs) 强调色可读提亮，[SettingsWindow.Apps.cs](../src/Views/SettingsWindow.Apps.cs) 管理应用页，[SettingsPreviewDock.cs](../src/Views/SettingsPreviewDock.cs) 调音台实时预览 |
| 文件夹与点外收起 | [FolderWindow.cs](../src/Views/FolderWindow.cs) | [OutsideClickMonitor.cs](../src/Views/OutsideClickMonitor.cs) 监听鼠标，[FolderClick.cs](../src/Services/FolderClick.cs) 判断按下和松开位置 |
| 图标与搜索 | [IconService.cs](../src/Services/IconService.cs) | [ShortcutResolver.cs](../src/Services/ShortcutResolver.cs) 解析 `.lnk`/`.url`/Steam 兜底，[IconNormalizer.cs](../src/Services/IconNormalizer.cs) 归一化，[DesktopSearchService.cs](../src/Services/DesktopSearchService.cs) 负责桌面 Office 搜索 |
| 桌面、任务栏与原生托盘 | [VisibilityController.cs](../src/Services/VisibilityController.cs) | [TaskbarWorkArea.cs](../src/Services/TaskbarWorkArea.cs) 处理工作区，[NativeTray.cs](../src/Services/NativeTray.cs) 按任务栏句柄缓存并触发原生托盘，[NativeMethods.cs](../src/Services/NativeMethods.cs) 集中声明跨模块 Win32 API |

## 两类配置与恢复标记

- [DockConfigService.cs](../src/Services/DockConfigService.cs) 管理数据目录（默认 `%APPDATA%\TuckDock`）和 `dock.txt`。固定布局、最近取消固定记录与「我的应用」清单（`[apps-v1]`）一起原子保存，收纳的快捷方式存入 `Shortcuts`。
- [AppSettings.cs](../src/Services/AppSettings.cs) 管理 `settings.txt`。具备首尾截断检测、损坏备份回退（`settings.txt.bak`）、读取受阻保护（`.original`）与设置页重试保存。开机自启由 [AutoStartService.cs](../src/Services/AutoStartService.cs) 单独核对与管理。
- `icons-hidden.flag` 和 `taskbar-hidden.flag` 用于崩溃/异常退出后的桌面与任务栏恢复。

测试与验证入口见 [tests](../tests/)、[probe](../probe/) 与 [开发规范](../CONTRIBUTING.md)。
