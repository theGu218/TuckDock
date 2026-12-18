# TuckDock 项目交接

> **2026-12-19**　TuckDock 是 Windows 主屏悬浮应用栏与独立状态区（C# 12 / WPF / .NET Framework 4.8，零运行依赖）。当前正式版为 **`v1.2.2`**，桌面图标切换升级为 `explorer.exe` 原生 `WM_COMMAND 0x7402` 优先路径并兼容 Win11 24H2/25H2 动态壁纸，全部提交 CI 全绿。

## 一分钟接手

1. 仓库位于含 `TuckDock.csproj` 和 `.git` 的 `tuckdock/` 目录，分支 `main`，远端 [theGu218/TuckDock](https://github.com/theGu218/TuckDock)。
2. 遵循简体中文与 [开发规范](../CONTRIBUTING.md)（一个功能块 = 独立代码+测试 commit + 文档/截图 commit，每推必查 CI 绿灯）。
3. 改交互前先读 [产品与交互约定](DESIGN.md)，找代码入口看 [源码导航](ARCHITECTURE.md)，已知缺口见 [已知问题](ISSUES.md)，路线见 [路线图](ROADMAP.md)，历史证据见 [验证记录](VERIFICATION.md)。

## 当前已完成的核心能力（`main`）

- **主栏与溢出**：居中优先、空间不足时向左让位避开状态区；逐级先缩间距再缩图标；仍放不下时按「前台应用 > 文件夹 > 运行中 > 最近使用」优先级收进 2×2 叠放图标 `+N`（去除了分隔竖线）。
- **自动下沉与避让**：支持「始终显示 / 自动隐藏 / 智能隐藏」，支持有窗口快收（默认 1.5s）+ 纯桌面无窗口慢收（默认 6s）；非模态设置/搜索窗仅前台激活时锁住主栏；全局坐标自动清掉悬停粘滞；兼容自绘标题栏 F11 真全屏。
- **应用中心**：顶部「我的应用 / 全部应用」双页签 + 鼠标滚轮上下滚动；「我的应用」带 2×2 缩略图文件夹；「全部应用」只读扫描开始菜单并按 6 大用途聚合成 2×2 类别卡片，优先过滤卸载/激活/文档/FAQ 杂项、同套件只留 1 个主入口，顶部搜索按真实目标 URL/exe 跨源去重。
- **窗口合并与多窗口预览**：识别 Chrome 等快捷方式的无害来源参数（`--source-shortcut-location=...`）以合并固定项与运行项；保留带实质功能参数快捷方式的独立性；多窗口支持悬停 DWM 缩略图与仅标题模式。
- **设置窗口**：非模态单实例、最小化可从任意入口还原、保存失败支持托盘气泡与页内重试；零依赖手写 Win11 卡片风格、分组文案与收起/弹出档位化（精确数值收入「高级」折叠）。
- **桌面、任务栏与原生托盘**：三层显隐保护（运行校正 + 正常退出恢复 + 异常标记恢复）；`NativeTray` 按任务栏句柄缓存复用，隐藏任务栏后点击 `∧` 稳定开关原生隐藏图标面板。

## 本地构建与验证命令

仓库若继承低完整性标签，先在 PowerShell 设置 `TUCKDOCK_OUTPUT` 到普通用户可写目录，确保进程完整性级别为 `Medium`：

```powershell
$env:TUCKDOCK_OUTPUT = Join-Path $env:LOCALAPPDATA 'TuckDock-work-build'
.\build.ps1
.\tests\run-tests.ps1
$exe = Join-Path $env:TUCKDOCK_OUTPUT 'TuckDock.exe'
& $exe --integrity
powershell.exe -NoProfile -STA -File .\probe\catalog.ps1 -Exe $exe
powershell.exe -NoProfile -STA -File .\probe\settings.ps1 -Exe $exe
powershell.exe -NoProfile -STA -File .\probe\settings-modal.ps1 -Exe $exe
powershell.exe -NoProfile -STA -File .\probe\keyclick.ps1 -Exe $exe
powershell.exe -NoProfile -STA -File .\probe\preview.ps1 -Exe $exe
.\verify.ps1
```

涉及真实任务栏/桌面的 `probe/shell.ps1` 和 `probe/visibility.ps1` 仅在退出 TuckDock 且桌面图标与任务栏均可见时手动执行。
