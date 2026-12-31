# 验证记录

## 2026-12-31 · v1.5.1 补丁验证（紫蓝星云星河实底设置窗 + 高对比纯白文字 + 顶部整栏可拖动）

- **功能原子提交**：`a427585`
  - 单元测试：**`PASSED: 150  FAILED: 0`**；
  - UI 与设置窗回归探针：`probe/settings.ps1` **13/13 PASS**、`probe/settings-modal.ps1` **15/15 PASS**、`probe/preview.ps1` **95/95 PASS**（桌面页一屏约束保持）；
  - 标题栏全宽拖拽命中测试：`TITLE_DRAG_HIT_CENTER=True`（标题栏中右空白处 `(420, 19)` 准确命中 `TitleBarDragArea`）；
  - 真实 WPF 编译渲染通用页与外观页目视核对通过，用户本机实机试用确认通过。

## 2026-12-31 · v1.5.0 正式版验证（玻璃同源设置窗与调音台预览 + 最大化窗口对称还原 + 主栏跟手左右拖动）

- **设置窗视觉与调音台预览（3 笔代码原子提交）**：`51bbeb1`（视觉基座 + `AccentMath` 单测）、`884e5c9`（玻璃窗壳 + 竖 Dock 导航 + 无卡片盒分组行）、`417bc3f`（外观/动画页实时迷你 Dock 调音台预览 `SettingsPreviewDock` + `probe/settings.ps1` 10 → 13 项断言 + 6 张渲染图目视核对）。
- **最大化还原与多窗口对称一键收放**：提交 `4f5f84c`
  - 单元测试 `149/149`（新增 `v1.5.0 MultiWindow_RestoreMaximizeAndBatch`，校验 `WPF_RESTORETOMAXIMIZED → SW_SHOWMAXIMIZED` 及多窗批次对称还原）；
  - 真实窗口探针 `probe/windows.ps1` **20/20 PASS**（新增双最大化窗口一键收起后再次点击同时还原且均保持 `IsZoomed == true` 实测断言）。
- **主栏图标跟手左右拖动与运行区可拖动固定**：提交 `22bd67b`
  - 单元测试：**`PASSED: 150  FAILED: 0`**（新增 `v1.5.0 DockDrag_SlotMathAndReorder`）；
  - 专项实时拖动探针 `drag-e2e` **8/8 PASS**（固定区跟手重排、`Esc` 取消复原、运行区重排持久化、运行区左拖进固定区按精确插入位直接固定）；
  - 全套 UI 与系统回归探针全绿：`probe/preview.ps1` **95/95**、`probe/windows.ps1` **20/20**、`probe/flash-e2e` **19/19**、`probe/settings-modal.ps1` **15/15**、`probe/settings.ps1` **13/13**、`probe/catalog.ps1` **25/25**、`probe/launch.ps1` **4/4**、`probe/keyclick.ps1` **4/4**。

## 2026-12-30 · v1.4.3 正式版验证（点击一键最小化、版本化启动器归并、新消息强提醒与隐藏态探头/底边呼吸光条）

- **原子提交 1（单/多窗口点击收起优化 + 版本化启动器同名归并）**：`c798be3` — [CI Run 52728083140](https://github.com/theGu218/TuckDock/actions/runs/52728083140) `success`
  - 单测 `144/144`（新增 `v1.4.3 VersionedLauncher_SameNameMatching` 与 180ms 已有窗口冷却断言）、`probe/windows.ps1` `17/17`、`probe/preview.ps1` `95/95` PASS。
- **原子提交 2（`RegisterShellHookWindow` / `HSHELL_FLASH` 新消息闪烁监听与橙色提醒）**：`c659613` — [CI Run 52730607881](https://github.com/theGu218/TuckDock/actions/runs/52730607881) `success`
  - 单测 `145/145`（新增 `v1.4.3 FlashTracker_MarkMatchAndClear`）、真实 Win32 `FlashWindowEx` 隐藏态端到端探针 `14/14` PASS、`probe/windows.ps1` `17/17`、`probe/preview.ps1` `95/95`、`probe/keyclick.ps1` `4/4` PASS。
- **原子提交 3（橙红发光圆角底板 + 右上角红橙未读角标 + 来消息 2 连轻跳）**：`13e7459` — [CI Run 52760126829](https://github.com/theGu218/TuckDock/actions/runs/52760126829) `success`
  - 单测 `145/145`、真实 Win32 `FlashWindowEx` 探针 `14/14`（校验 `AlertBackdrop` ZIndex=-1、`AlertBadge` ZIndex=2 与 `Children[0]` 图标本体不变）、`probe/windows.ps1` `17/17`、`probe/preview.ps1` `95/95`、`probe/keyclick.ps1` `4/4` PASS。
- **原子提交 4（隐藏态 2.6s 自动探头 + 鼠标穿透底边呼吸光条 `EdgeAlertWindow` + 设置页三项开关）**：`1322445` — [CI Run 52761055661](https://github.com/theGu218/TuckDock/actions/runs/52761055661) `success`
  - 单元测试：**`PASSED: 146  FAILED: 0`**（新增 `v1.4.3 MessageAlert_SettingsAndPolicy`）；
  - 真实 Win32 `FlashWindowEx` 端到端探针：**19/19 PASS**（覆盖隐藏态自动探头、底边光条自动显隐、Win32 点击穿透扩展样式 `0x080000A0` 与切回前台/关闭清理）；
  - 全套核心 UI 回归探针：`probe/windows.ps1` **17/17**、`probe/preview.ps1` **95/95**、`probe/settings.ps1` **10/10**、`probe/settings-modal.ps1` **15/15**、`probe/keyclick.ps1` **4/4** 全通过；用户本机现场实机试用确认通过。

## 2026-12-29 · v1.4.2 补丁验证（核心源码轻量化精简与结构重构，净减 873 行、67 → 61 文件）

- **原子提交 1（统一跨文件 Win32 声明与重复系统工具）**：`aa35e8c` — [CI Run 52446197279](https://github.com/theGu218/TuckDock/actions/runs/52446197279) `success`
  - 单测 `143/143`、`probe/preview.ps1` `95/95`、`probe/windows.ps1` `15/15`、`probe/visibility.ps1` PASS、`probe/catalog.ps1` `25/25` PASS。
- **原子提交 2（清理 5 个零调用死方法并合并 7 个超碎小文件）**：`0272cf5` — [CI Run 52447203358](https://github.com/theGu218/TuckDock/actions/runs/52447203358) `success`
  - 单测 `143/143`、`probe/preview.ps1` `95/95`、`probe/catalog.ps1` `25/25`、`probe/visibility.ps1` PASS、`probe/settings.ps1` `10/10` PASS。
- **原子提交 3（`AppSettings.cs` 布尔与数值配置读写表驱动化）**：`2f1f63e` — [CI Run 52447654327](https://github.com/theGu218/TuckDock/actions/runs/52447654327) `success`
  - 单测 `143/143`、`probe/settings.ps1` `10/10`、`probe/settings-modal.ps1` `15/15` (`MODAL OK`)、`probe/preview.ps1` `95/95` PASS。
- **原子提交 4（共用浅色主题工厂精简应用中心与设置页 UI 样板）**：`b1168b2` — [CI Run 52469835924](https://github.com/theGu218/TuckDock/actions/runs/52469835924) `success`
  - 单元测试：**`PASSED: 143  FAILED: 0`**；
  - UI 回归探针：`probe/preview.ps1` **95/95**、`probe/catalog.ps1` **25/25**、`probe/windows.ps1` **15/15**、`probe/settings-modal.ps1` **15/15**、`probe/settings.ps1` **10/10**、`probe/keyclick.ps1` **5/5** 全通过；实机渲染设置页与应用中心截图目视核对无视觉变形。

## 2026-12-27 · v1.4.1 补丁验证（修复入场槽位未触发父容器重排导致的重叠裁切 + 临时运行区稳定顺序）

- **原子提交 1（`SlotFactor` 父容器重排修复 + 入场并发与隐藏收尾加固）**：`4560ac5` — [CI Run 52066286191](https://github.com/theGu218/TuckDock/actions/runs/52066286191) `success`
  - **先红后绿**：在旧版 `v1.4.0` 二进制上稳定复现 `FAIL Panel ActualWidth did not grow after Enter! got=356 expected=408`；修复后 `ActualWidth` 精确撑开至 `408 / 460`，末端入场、中间插入、45ms 连开双窗及退场还原的真实横坐标与不透明度全部通过（`PASS REPRO_LAYOUT_ALL_GREEN`）；单测 `142/142`、`probe/preview.ps1` `95/95` PASS。
- **原子提交 2（临时运行区按首次开启顺序稳定排列）**：`2a9ecbd` — [CI Run 52066552914](https://github.com/theGu218/TuckDock/actions/runs/52066552914) `success`
  - 单元测试：**`PASSED: 143  FAILED: 0`**（新增 `v1.4.1 RunningOrder_StableAppendAndReopen`）；真实布局坐标探针 `PASS REPRO_LAYOUT_ALL_GREEN`、`probe/preview.ps1` `95/95` PASS。

## 2026-12-26 · v1.4.0 正式版验证（状态栏首帧实时时间、开始按钮原生唤起、事件驱动秒级响应与 Dock 丝滑过渡动效）

**原子提交链与 GitHub Actions CI（4/4 全绿）**

- **原子提交 1（状态栏呼出首帧前实时刷新时间与状态 + 常显 1 秒校对）**：`f7500ab` — [CI Run 51878060128](https://github.com/theGu218/TuckDock/actions/runs/51878060128) `success`
  - 状态栏首帧专项探针 `StatusWindow_RevealRefreshesBeforeFirstFrame` PASS（验证 `Expand()` 显示第一帧前即完成时间刷新）；单测 `140/140` + `probe/preview.ps1` `95/95` PASS。
- **原子提交 2（开始按钮原生 `SC_TASKLIST` 唤起 + 外壳浮层延后至鼠标路由收尾）**：`6fa42c4` — [CI Run 51878694823](https://github.com/theGu218/TuckDock/actions/runs/51878694823) `success`
  - 本机 Win11 隐藏任务栏实测 `PostMessage(Shell_TrayWnd, WM_SYSCOMMAND, SC_TASKLIST, 0)` 稳定打开并切换关闭开始菜单；`probe/keyclick.ps1` 4/4 (`KEYCLICK OK`)、`probe/settings-modal.ps1` 15/15 (`MODAL OK`)、`probe/preview.ps1` `95/95` PASS。
- **原子提交 3（顶层窗口事件钩子 ~90ms 秒级响应 + 策略 1 悬停刷新与固定项原地更新）**：`de8c2ed` — [CI Run 51879166806](https://github.com/theGu218/TuckDock/actions/runs/51879166806) `success`
  - 单元测试 `141/141`（新增 `WindowSync_EventFilterAndStrategy1`）；专项探针实测固定项小白点切换零重建（`InPlace_PinnedRunningDot_ZeroRebuild`）与外部窗口真实事件钩子触发（`ForegroundTracker_LiveWinEventHook_Fired`）；`probe/preview.ps1` `95/95` PASS。
- **原子提交 4（局部增量更新与图标入退场、重排及小白点平滑过渡动效 · 方案 A）**：`c6d1b82` — [CI Run 51879721023](https://github.com/theGu218/TuckDock/actions/runs/51879721023) `success`
  - 单元测试：**`PASSED: 142  FAILED: 0`**（新增 `DockTransition_SlotWidthAndCurves`）；
  - 动画专项探针 4/4 PASS（`AnimatedEnter_PreservesSurvivorsAndSettles`、`AnimatedExit_ShrinksCollapsesAndRemovesCleanly`、`AnimatedReorder_ReusesTilesAndGlidesCleanly`、`MidTransition_RenderDock_ZeroGhosts`）；
  - 全套核心 UI 回归探针全绿：`probe/preview.ps1` **95/95**、`probe/keyclick.ps1` **4/4**、`probe/settings.ps1` **10/10**、`probe/settings-modal.ps1` **15/15**、`probe/catalog.ps1` **25/25**。

## 2026-12-23 · v1.3.1 补丁验证（应用中心搜索去重清理失效项 + 桌面拖入智能移位与原因提示）

- **原子提交 1（应用中心搜索隐藏同名失效重复项 + 失效项降权 + 一键清理失效项）**：`fe7d3be` — [CI Run 51352286804](https://github.com/theGu218/TuckDock/actions/runs/51352286804) `success`
  - 单元测试：`PASSED: 139  FAILED: 0`（新增 `v1.3.1 Catalog_SearchHidesMissingDuplicateAndDemotesMissing`）；`probe/catalog.ps1` **25/25 PASS**。
- **原子提交 2（桌面拖入已固定项目跨分组智能移位 + 明确原因气泡提示）**：`1037191` — [CI Run 51353102961](https://github.com/theGu218/TuckDock/actions/runs/51353102961) `success`
  - 单元测试：**`PASSED: 140  FAILED: 0`**（新增 `v1.3.1 DragDrop_RelocateFromFolderToRoot`）；专项拖放探针 **3/3 PASS**（跨文件夹移位、同位置防重复原因提示、非本地路径拒绝原因提示）；`probe/preview.ps1` **95/95 PASS**。

## 2026-12-19 · v1.3.0 正式版验证（单/多窗口实时全屏预览、状态栏原生菜单、通用应用归并、覆盖窗口胶囊底板与右键关窗）

- **代码与测试提交**：`f1c99da` — [CI Run 50496557450](https://github.com/theGu218/TuckDock/actions/runs/50496557450) `success`
- **单元测试**：**`PASSED: 138  FAILED: 0`**（新增 `v1.3.0 Shortcut_AumidAndAppKey`、`v1.3.0 AppWindow_SameInstallTreeAndMatching`、`v1.3.0 Backdrop_OptInAndWindowOverlap`、`v1.3.0 Avoidance_IgnoresClickThroughOverlays`）
- **核心 UI 探针全绿**：
  - `probe/preview.ps1`：**95/95 PASS**
  - `probe/settings.ps1`：**10/10 PASS**
  - `probe/settings-modal.ps1`：**15/15 PASS**
  - `probe/catalog.ps1`：**25/25 PASS**
  - `probe/launch.ps1`：**4/4 PASS**（含 `explorer.exe` 父进程校验）
  - `probe/keyclick.ps1`：**3/3 PASS**
- **专项实机验证**：
  - 本机 Steam（`Steam.lnk → D:\steam\Steam.exe` 命中 `steamwebhelper.exe`）与 Watt Toolkit（`Watt Toolkit.lnk → aumid:4651ED44255E.47979655102CE_k6txddmbb6c52!App` 命中 `Steam++.exe`）实时归并双双命中（`SteamHits=1, WattHits=1`）。
  - 单窗口缩略图预览 + 卡片悬停全屏 DWM 实时预览浮层开关与清理：5/5 PASS。
  - 覆盖窗口自动胶囊底板开关（默认关闭 → 开启覆盖窗口切换磨砂胶囊并自适应工具前景色 → 过滤 QQ 屏幕共享 `WS_EX_TRANSPARENT` 穿透边框回纯桌面复原透明）：全部实测通过。
  - 主栏右键「关闭窗口 / 关闭全部窗口（2）」独立测试窗实测：5/5 PASS。

## 2026-12-19 · v1.2.2 补丁验证（Win11 24H2/25H2 + 动态壁纸原生 0x7402 桌面显隐）

- **修复提交**：`2c03f7d` — [CI Run 50335993775](https://github.com/theGu218/TuckDock/actions/runs/50335993775) `success`
- **单元测试**：`PASSED: 134  FAILED: 0`（新增 `v1.2.2 DesktopIcons_NativeToggleGuard`，验证仅在状态不一致时发原生翻转命令）
- **实机验证**：在 Windows 11 + Wallpaper Engine 真机上实测 `SendMessageTimeout(SHELLDLL_DefView, WM_COMMAND, 0x7402)` 响应 `sent=1`，`SysListView32` 准确完成 `True -> False -> True` 切换且 `HideIcons` 还原为 `0`。

## 2026-12-18 · v1.2.1 补丁验证（工作区回弹自动维持 + explorer 外壳委托启动）

- **块 1（底部工作区维持与标记去重）**：提交 `0cea664` — [CI Run 50330847991](https://github.com/theGu218/TuckDock/actions/runs/50330847991) `success`
  - 单元测试：`PASSED: 133  FAILED: 0`（新增 `v1.2.1 WorkArea_MaintainHiddenAndDedupFlag`，覆盖接管/未接管/外部显示与 `area=` 去重）。
- **块 2（`explorer.exe` 外壳委托启动）**：提交 `1482e1a` — [CI Run 50331414103](https://github.com/theGu218/TuckDock/actions/runs/50331414103) `success`
  - 实机探针 `probe/launch.ps1` **4/4 PASS**：实测 `PASS launched process detaches to explorer.exe (parent=16512, self=162684)`，验证新启动进程父进程归属 `explorer.exe`。

## 2026-12-18 · v1.2.0 正式版验证（社区 PR #2/#5 验收 + 归档安全护栏）

- **合并提交与护栏提交**：
  - 社区 PR #2（自定义应用图标 `src/app.ico`）+ PR #5（桌面自动收录、新建菜单、拖入真实文件夹归档、安全移到回收站、右键菜单自动关闭）：`c452a8d` — [CI Run 50203590217](https://github.com/theGu218/TuckDock/actions/runs/50203590217) `success`
  - 拖放归档安全护栏（禁止移走受保护目录与非桌面 `.exe` 程序本体）：`9b25c64` — [CI Run 50280420761](https://github.com/theGu218/TuckDock/actions/runs/50280420761) `success`
- **本地全量验证证据**：
  - 单元测试：**`PASSED: 132  FAILED: 0`**（含 `DeleteGuard`、`CollectedShortcutMap`、`WatchDesktop` 与 `ArchiveGuard_ProtectsInstalledExeAndProtectedDirs`）
  - 全部窗口 UI 探针全绿：`probe/preview.ps1` **95/95 PASS**、`probe/catalog.ps1` **25/25 PASS**、`probe/settings-modal.ps1` **15/15 PASS**、`probe/settings.ps1` **10/10 PASS**、`probe/keyclick.ps1` **3/3 PASS**
  - Inno Setup 7（含 `SetupIconFile=src\app.ico`）试编成功，目视核对 `src/app.png` 与新版 `docs/dock-window.desktop.png` 无误。

## 2026-12-17 · v1.1.0 正式版验证（设置卡死修复 + 后台自动更新与一键升级）

- **块 1（设置卡死崩溃修复）**：提交 `d5e0599` — [CI Run 50057493883](https://github.com/theGu218/TuckDock/actions/runs/50057493883) `completed / success`
  - **先红后绿**：`probe/settings-modal.ps1` 新增关于页反复重建与失焦再激活回归断言；修复前复现 `FAIL About page survives repeated rebuilds without visual parent crash` 并激活卡死超时，修复后 **15/15 PASS (`MODAL OK`)**，`probe/settings.ps1` **10/10 PASS**。
- **块 2（后台自动更新 + 四处小红点 + 更新内容展示 + 应用内一键更新）**：提交 `482c882` — [CI Run 50058714649](https://github.com/theGu218/TuckDock/actions/runs/50058714649) `completed / success`
  - **单元测试**：`PASSED: 127  FAILED: 0`（新增 `Update_InstallKindAndAssets`、`Update_Sha256SumsAndNotes`、`Update_PortableScriptEndToEnd`，真实运行便携版更新脚本验证替换、保留用户数据目录、临时目录清理与损坏包回滚保护）。
  - **视觉自审**：自渲染带模拟新版本红点的「关于与诊断」更新内容卡片及状态区齿轮小红点，目视确认布局、红点对齐与滚动框无误。

## 2026-12-17 · v1.0.1 补丁验证（放行 High 运行级别 + asInvoker 清单）

- **修复提交**：`93fcb73` — [CI Run 50054683303](https://github.com/theGu218/TuckDock/actions/runs/50054683303) `completed / success`
- **单元测试**：`PASSED: 124  FAILED: 0`（新增 `v1.0.1 Startup_IntegrityPolicy`，覆盖 `Low` 拦截、`Medium` 放行、`High+High` 静默放行、`High/System+Medium` 放行并温和提示及 `null/unknown` 容错）
- **实机核查**：嵌入清单验证 `HAS_AS_INVOKER=True`；本机实测 `GetProcessIntegrityLevel()` 与 `GetShellIntegrityLevel()` 均返回 `Medium`。

## 2026-12-17 · v1.0.0 正式版验收（全部原子块 CI 全绿 + 实机验收通过）

**原子提交链与 GitHub Actions CI（8/8 全绿）**

| 块 | 提交 | 内容 | CI Run |
| --- | --- | --- | --- |
| 块 1 | `0a00ccb` | 原生托盘箭头按句柄缓存复用与隐藏前等待（修复隐藏任务栏后 `∧` 失效） | [49842150172](https://github.com/theGu218/TuckDock/actions/runs/49842150172) success |
| 块 2a | `0997f71` | 应用中心重构：双页签「我的应用 / 全部应用」、类别卡片、2×2 文件夹缩略图、滚轮浏览 | [49842749104](https://github.com/theGu218/TuckDock/actions/runs/49842749104) success |
| 块 2b | `96fede1` | 应用中心优先过滤卸载/激活/文档/FAQ 杂项、同套件只留主入口、跨源按目标 URL/exe 去重 | [49843588486](https://github.com/theGu218/TuckDock/actions/runs/49843588486) success |
| 块 3 | `91f0cf1` | 修复全屏/最大化时主栏无法下沉（后台设置窗锁死 + `HasPointer` 粘滞 + 自绘标题栏真全屏）+ 有窗快收/无窗慢收 | [49844568398](https://github.com/theGu218/TuckDock/actions/runs/49844568398) success |
| 块 4 | `5c856ff` | 主栏溢出 D1+D2：取消对称双倍扣宽、居中优先左移让位、先缩间距再缩图标 | [49845318629](https://github.com/theGu218/TuckDock/actions/runs/49845318629) success |
| 块 5 | `2c1c45c` | 主栏溢出 D3+D4：2×2 叠放图标 `+N` 替代 `\| ⋯`、去竖线、智能收起优先级与运行点 | [49846078897](https://github.com/theGu218/TuckDock/actions/runs/49846078897) success |
| 块 6 | `df7ecfc` | 设置窗口 S1：零依赖 Win11 开关、滑块、导航图标与柔和配色 | [49847059515](https://github.com/theGu218/TuckDock/actions/runs/49847059515) success |
| 块 7 | `6780c4b` | 设置窗口 S2+S3：全 7 页卡片分组、文案重写、收起/弹出档位化与高级数值折叠 | [49849656539](https://github.com/theGu218/TuckDock/actions/runs/49849656539) success |
| 块 8 | `0c6260e` | 忽略快捷方式无害来源参数（如 Chrome `--source-shortcut-location`），修复运行中图标未合并 | [49852786091](https://github.com/theGu218/TuckDock/actions/runs/49852786091) success |

**本地全量验证与实机验收证据**

- 编译：`BUILD OK`（GUI 子系统 2，Medium 完整性级别）
- 单元测试：`PASSED: 123  FAILED: 0`（覆盖 `NativeTray`、杂物优先级与套件单主入口、Steam URL 跨源去重、自绘标题栏全屏、有窗快收/桌面慢收、左移让位、智能收起优先级、设置档位化与自定义值保留、Chrome 无害来源参数合并）
- 实机与界面探针：
  - `probe/shell.ps1`（先红后绿）：修复前 `popup=False` 复现失败；修复后隐藏任务栏下 `popup=True` / `popup=False` 正常开关，工作区完整恢复 `0,0,2560,1368`
  - `probe/catalog.ps1`：**25/25 PASS**（双页签、滚轮上下滚动、2×2 文件夹、类别卡片、列表与辅助项开关、跨源搜索、拖放排序与固定主栏）
  - `probe/preview.ps1`（含 `overflow.ps1`）：**95/95 PASS**（含桌面页一屏无滚动条、D1–D4 溢出优先级与左移）
  - `probe/settings.ps1`：**10/10 PASS**；`probe/settings-modal.ps1`：**13/13 PASS**；`probe/keyclick.ps1`：**3/3 PASS**
- 自渲染截图并逐张目视核对（均无隐私内容）：`dock-window.png`、`dock-window.catalog.png`、`dock-window.catalog.all.png`、`dock-window.settings.png`、`dock-window.animation.png`、`dock-window.apps.png`、`dock-window.desktop.png`、`dock-window.retry.png`、`dock-window.more.png`
- 用户 Windows 11 实机总验通过：原生托盘 `∧`、应用中心双页签与过滤去重、全屏/最大化快收与纯桌面慢收、主栏 2×2 叠放图标、Win11 卡片式设置与 Chrome 图标合并均符合预期，确认发布正式版 `v1.0.0`。

## 2026-12-16 · preview.9 候选（本地，待试用）

**范围**　手动更新（检查/通道/下载最新版/日志链接）+ 反馈入口（Issues 模板+复制诊断）+ 议题A（tile 点击释放捕获）+ B1 类别卡片 + B3 同目标去重；删除 updater/自动安装/签清单/密钥工具。

**先红后绿**　probe/keyclick.ps1：修复前 FAIL「click releases mouse capture」，修复后 3/3 PASS；probe/import.ps1 加卡片断言后 16/16；单测加 Import_DedupeByTarget 后 114/114；settings-modal 13、settings 10、catalog 19、preview 94 全过；verify.ps1 截图重生成。

**提交链与失误记录**　c1 524930e（B1+B3）、c2 ae583e8（手动更新+反馈+删除）、c3 535b789（议题A）。过程中 c1 误带 git rm 暂存删除、c2 漏 DockWindow 属性 removal 与 tests csproj 裁剪，各以 amend+force-with-lease 修正（均为数秒内自有提交，未影响他人）；教训已写入 CONTRIBUTING 硬规则执行细节：提交前核对暂存区与块边界。

**仍缺证据**　真实点击后 Start/搜索是否留存（需用户退出常驻 Dock 后实机，单实例互斥会阻塞测试实例）；真实开始菜单导入卡片体验；反馈/诊断复制实机；旧设置键兼容已单测覆盖。

## 2026-12-16 · 0.2.0-preview.8 发布

**发布**　tag v0.2.0-preview.8 → df7e5a72b6c0d8ce89456cf422f2280dbf3aee39；Release https://github.com/theGu218/TuckDock/releases/tag/v0.2.0-preview.8 （prerelease）。产物：portable.zip / setup.exe / SHA256SUMS.txt，三者回下载哈希与本地产物一致（zip 70c160e6…、setup e3b22ae2…）。CI https://github.com/theGu218/TuckDock/actions/runs/49803528494 success。

**提交链**　c1 99a37f1（代码，CI 红：csproj 引用被拆到 c2 所致）→ c2 151a3d0（文档+版本+引用，CI 红：updater/Program.cs 漏 stage）→ c3 df7e5a7（补 Program.cs，CI 绿）。两次红均为提交拆分失误，非代码缺陷；已按红线修复后发布。

**通道说明**　本环境 git HTTPS POST 与 uploads.github.com 大 bodies 间歇被出口代理切断；c2/c3 经 GitHub REST blob/tree/commit 落地（内容与本地一致），上传通过关闭 Expect:100-continue 后成功。gh CLI 因 Go TLS 握手超时不可用，发布走 REST。

**仍待办**　两议题（Win/搜索键、界面类别卡片）方案待用户确认；签名密钥未建立（自动安装关闭）；实机验收矩阵缺口见 ISSUES。

## 2026-12-16 · Preview 9/10（本地开发版，未推送）

**Preview 9 自动更新**　单测 4 项（版本序、白名单、清单验签含篡改/错钥、通道与降级）；probe/update.ps1 端到端 6 项：隔离 APPDATA 下便携替换+就绪握手成功（exit 0、白名单替换、备份清理）、无就绪超时回退（exit 1、恢复旧文件、failed.txt 记录）。publish.ps1 本地产出 ZIP 5 文件校验 + SHA256SUMS（zip+setup）；tools/sign-manifest.ps1 测试密钥干跑验签 True。签名公钥未内置 → 自动安装按设计关闭，仅检查/通知/手动下载。

**Preview 10 代码侧**　单测 4 项（触底停留唤出即使被遮挡、真全屏抑制、双控制器独立、搜索限深/上限标记）；搜索 walker 逐目录容错+跳重解析点+后台取消；搜索窗英文与上限提示；托盘准备去 UI 同步等待；滑块合帧。

**回归**　单测 PASSED: 115 FAILED: 0；probe/settings-modal 13、settings 10、catalog 19、preview 94、import 15、update 6 全过；verify.ps1 截图重生成。probe/windows 前台断言仍为已记录老问题。

**过程缺陷与修正**　探针曾把 exe.config 写成纯文本导致 SxS 启动失败（产品无缺陷，探针改合法 XML）；node 写出的含中文 ps1 无 BOM 被 PS 5.1 按 GBK 误读（补 BOM）；PS 5.1 不支持部分新语法（改写法/拆脚本）。

**仍缺证据（需用户在场/回来确认）**　真实 GitHub 发布上的检查/下载/安装全流程（需先建立签名密钥并正式发布一版）、自动安装时机真实体验、状态区/主栏真实鼠标触底、搜索真实大桌面耗时、更新器安装版静默升级真实卸载残留。两个待讨论议题（Win/搜索键、界面类别卡片）见 DISCUSSION-20261216.md，未改代码。

## 2026-12-16 · Preview 8 导入改造与白纸图标（本地开发版）

**范围**　开始菜单导入预览勾选/分类/分组/批次撤销/批量管理；快捷方式图标解析重做（.url/.lnk、编码、Steam 兜底、泛型拒绝、缓存、收纳改写）。改动：`ProgramShortcuts.cs`、`ShortcutResolver.cs`（新增）、`ImportBatch.cs`（新增）、`IconService.cs`、`IconNormalizer.cs`、`ShortcutStore.cs`、`AppCatalog.cs`、`DockWindow.Catalog.cs`、`AppCenterWindow.cs`、`ImportPreviewWindow.cs`（新增）；新增 `probe/import.ps1`。

**先红后绿**　图标管线先写单测再修：修复前 4 项 FAIL（收纳改写、失效 lnk 占位、泛型拒绝等），修复后全绿；期间定位两个真实缺陷——泛型签名跨尺寸缩放插值不可比（改为原始尺寸哈希、三档基线），以及 `,0` 逗号位置 0 被漏判。导入为新功能，`probe/import.ps1` 15 项断言覆盖默认勾选、分类筛选、导入分组、批次持久化、重复导入去重、撤销清理、批量移除。

**回归**　单测 PASSED: 107 FAILED: 0；probe/settings-modal 13/13；probe/settings 10/10；probe/catalog 19/19；probe/preview 94/94；probe/import 15/15；verify.ps1 六张截图重生成并目视核对，新增 dock-window.import.png 与 dock-window.import.batch.png 目视核对。probe/windows 的前台切换断言仍失败，修复前构建对照同样失败，属 ISSUES 已记录老问题。

**偏离与适配**　批次记录独立存放 imports.txt（旧版 ParseFile 会把无 Tab 未知行误认为入口，嵌入 dock.txt 不兼容）；`AddToCatalog` 改返回新增列表，catalog 探针断言相应适配 `.Count`；net48 无 `Path.GetRelativePath` 与 `string.Contains(comparison)`，用子串截取与 IndexOf 替代；失效 .lnk 且无显式图标/Steam 兜底时直接占位，避免快捷方式箭头叠加干扰泛型判定。

**仍缺证据**　真实开始菜单导入（用户 202 项场景）、真实 Steam 与 GBK 中文路径样本（本机已不存在，改用合成样本端到端验证）、批量管理真实鼠标勾选、导入预览在大量条目下的图标加载耗时。交由用户试用核对。

## 2026-12-16 · Preview 8 设置窗口生命周期（本地开发版）

**范围**　设置非模态单实例、最小化还原、Dock 收放排除最小化窗口、页面激活同步、保存失败托盘通知、重命名归属与取消、颜色选择器归属。改动：`DockWindow.cs`、`SettingsWindow.cs`、`TrayIcon.cs`、`AppHost.cs`、`AppCenterWindow.cs`，新增 `probe/settings-modal.ps1`。

**先红后绿**　新探针使用隔离数据目录，不创建托盘、不改动系统界面。修复前 9 项 FAIL：模态禁用 Dock、永久置顶、最小化不收回 Dock、重开不还原、保存失败无外部通知、页面陈旧、重命名无归属、无取消、通知钩子缺失。修复后 13 项 PASS、MODAL OK、退出码 0，重复运行结果一致。探针限制：RaiseEvent 不触发 IsCancel 的输入管理器路径，取消以 DialogResult=false 等效模拟；真实 Esc/鼠标取消与托盘气泡点击待实机体验。

**回归**　单测 PASSED: 92 FAILED: 0；probe/settings 10/10；probe/catalog 12/12；probe/preview 94/94；verify.ps1 六张截图重新生成并目视核对，另新增还原态设置截图 dock-window.settings.nonmodal.png。

**已知问题复核**　probe/windows 的「Clicking second card selects the exact matching title」在当前环境失败；用修复前构建对照同样失败，与 ISSUES 已记录的模拟点击/前台锁问题一致，非本轮引入。真实多窗口体验仍待实机。

**环境说明**　仓库目录继承低完整性标签，bin 产物无法被 Medium 进程加载（0x80131515）。按 CONTRIBUTING 以 TUCKDOCK_OUTPUT=%LOCALAPPDATA%\TuckDock-dev-build 构建后运行探针与 verify。

**仍缺证据**　隐藏任务栏后最小化→还原的真实鼠标体验、托盘气泡点击打开设置、物理键盘 Esc 取消重命名、设置非模态下长时间并发操作。交由用户试用核对。

## 2026-12-16 · 上浮图标点击修复（本地开发版）

在 Preview 7（`1634fcd`）复现：图标上沿超出原占位的部分未命中，按下原占位时图标立即回落。代码提交 `9b0160b` 重新构建后验证。

```text
BUILD OK: %USERPROFILE%\Downloads\TuckDock-HoverClick-checks\TuckDock.exe (244736 bytes)
PASSED: 92  FAILED: 0
TESTS OK
```

- [点击检查](../probe/press.ps1) 28 项通过。底板全透明，图标大小 40 和 52，放大 150%，上浮 16，间距 10。分别检查上沿、原位置下沿、相邻入口、空白和丢失捕获。大小 52 时在上沿按住 180 毫秒再松手，示例程序只启动一次。另检查运行指示点、运行中应用和九宫格。
- 主栏和文件夹 94 项、设置 10 项、启动 3 项通过。应用中心的拖到左边缘排序检查有一次失败，同一构建独立重跑三次均通过 19 项，偶发原因待查。
- 已查看主栏、弹窗、设置和状态区的渲染结果。点击检查使用 WPF 窗口坐标命中和模拟鼠标事件，没有移动真实指针或实测物理拖拽。

![按住上浮的示例应用时的主栏](dock-window.pressed.png)

在项目根目录运行以下命令复测，`$exe` 指向构建出的程序。可选参数 `-PressShot` 指定按住时的截图路径。

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\probe\press.ps1 -Exe $exe
```

## 2026-12-16 · Preview 7 预发布

从 `f5835de` 审阅到 [56621a5](https://github.com/theGu218/TuckDock/commit/56621a5)，[代码 CI](https://github.com/theGu218/TuckDock/actions/runs/49739991976) 通过。按确认的范围交付四项 P0，同时包含 Preview 6 和应用中心。P1 单独跟进。

```text
BUILD OK: %USERPROFILE%\Downloads\TuckDock-Preview7-checks\TuckDock.exe (243712 bytes)
integrity=Medium
PASSED: 92  FAILED: 0
TESTS OK
```

| 本机检查 | 结果 |
| --- | --- |
| 设置保存与重试 | [设置窗口检查](../probe/settings.ps1) 10 项通过。锁定主文件后，原文件保留，修改仍有效。切换页面和重新打开窗口仍有[重试提示](dock-window.retry.png)，解除占用后重试成功 |
| 读取与恢复 | 单测覆盖旧格式、截断、损坏备份、越界字段、读写占用和临时文件清理。窗口显示备份来源，首次写回保留原备份 |
| 自启动 | 比较标准路径、大小写、不同路径、额外参数和空值。窗口操作使用模拟启动项，读取不写入，点修正后仅写一次。未更改真实注册表 |
| [真实显隐](../probe/visibility.ps1) | 13 项通过。临时配置操作真实桌面图标和任务栏，验证重新载入、独立恢复、使用真实标记模拟中断恢复，以及偏好文件被锁时先恢复再重试保存。初次检查传参类型错误，恢复现场并修正脚本后重跑通过 |
| [工作区与托盘](../probe/shell.ps1) | 5 项通过。主屏工作区高度 1368 → 1440 → 1368，核对现有和新建最大化窗口、原生托盘面板。前后桌面图标和任务栏均可见 |
| 其他回归 | 主栏 94 项、应用中心 19 项、启动 3 项通过。`--once` 退出码 0，前后个人配置和布局哈希未变。查看了主栏、状态区、设置各页及重试截图 |
| 多窗口 | 15 项曾完整通过。重复运行时，点击第二个同名示例或滚轮切换有前台检查失败。对照测试在 Preview 6 也观察到点击失败，有一次检查中点击前后前台均不属于示例程序。仍需核对真实操作，未认定原因或宣称已修复 |

### 开发规范审阅

1 处既有注释缺口和 5 项改进建议。已补显隐方法用途与失败参数说明，区分有效和无效字段，统一布尔与数值范围检查，集中查找设置窗口，改用具名控件引用。两项恢复测试保留各自的工作区样例，便于独立阅读。

### 需求审阅

3 项已处理。启动时文件被占用的重试现会保留原件和备份。越界设置会标明纠正并取消自动隐藏。用户明确要求显示后，即使 Explorer 暂时不可用，也会取消旧的隐藏偏好并在恢复时补试。

**未实测**　重启或注销登录、强制退出、重启资源管理器、改写真实启动项、安装卸载、QQ 通话和独占全屏。显隐测试保留正常退出路径，用残留标记模拟中断。历史验收结果按当时的版本记录。

## 2026-12-15 · 应用中心（开发版）

从 `32d9f7f` 审阅到 [cc21d5c](https://github.com/theGu218/TuckDock/commit/cc21d5c)，[功能 CI](https://github.com/theGu218/TuckDock/actions/runs/49537074378) 已通过。沿用 Preview 6 的版本字段，未打标签或发布。

| 检查 | 本轮结果 |
| --- | --- |
| `build.ps1`、`--integrity` | 0 警告、0 错误，输出 236032 字节，完整性级别 Medium |
| `tests/run-tests.ps1` | 82 项通过，0 项失败。新增 6 项覆盖旧布局、40 次取消固定并清空历史、独立移除与路径跟踪、搜索与去重、同组新增、清单局部损坏和临时目录导入 |
| [应用中心检查](../probe/catalog.ps1) | 19 项通过。使用临时配置和示例窗口，检查九宫格、后台图标、分页、跨组搜索、排序、分组、跨页拖放、撤销和关闭。另建空主栏并重读含 40 个示例入口的清单，找到第一个入口，重新固定并核对落盘结果 |
| 既有功能 | `probe/preview.ps1` 94 项、`probe/windows.ps1` 15 项、`probe/launch.ps1` 3 项均通过 |
| `verify.ps1` 与窗口截图 | 人工查看主栏、状态区、设置页、[应用中心](dock-window.catalog.png)、悬停、更多和示例窗口列表。只更新与本次改动有关的截图 |

### 开发规范审阅

复查并修复 4 项。清单单独损坏时先读备份并保留最新固定布局，首次重新保存时保护有效备份。撤销时还原完整快照。补齐跨页拖放。图标改为后台按页加载，过期结果不写入当前页。

### 需求审阅

复查并修复 4 项，其中撤销和跨页拖放与上述审阅重合。另两项是自动收录时过滤普通文档、向已有分组新增时避免反复创建同名文件夹。主栏搜索与「更多」的职责保持不变。

**未覆盖**　拖放通过窗口事件模拟，开始菜单扫描使用临时目录。未用实体鼠标连续拖放、未导入个人开始菜单、未在慢速网络路径上压测。本轮保留原版进程和真实桌面状态，未重跑下方的任务栏接管检查。

## 2026-12-15 · Preview 6 开发版

从 `63484ae` 审阅到 [162298a](https://github.com/theGu218/TuckDock/commit/162298a)。[交接文档 CI](https://github.com/theGu218/TuckDock/actions/runs/49530697308) 和[功能 CI](https://github.com/theGu218/TuckDock/actions/runs/49531291326) 均通过。未发布，完整设置修复按约定留到 Preview 7。

本机使用 SDK 10.0.405 和独立输出目录，构建 0 警告、0 错误。以下构建输出的用户目录用环境变量表示。

```text
BUILD OK: %USERPROFILE%\Downloads\TuckDock-Preview6-checks\TuckDock.exe (209920 bytes)
integrity=Medium
PASSED: 76  FAILED: 0
TESTS OK
```

| 检查 | 实测结果 |
| --- | --- |
| `probe/preview.ps1`，包含 `overflow.ps1` | 94 项通过。复查主栏悬停、波浪、两级联动、文件夹与菜单。新增容量边界、顺序与去重、运行项收纳、面板展开期间延迟重排、状态区避让、滚动模式和布局文件不变。早期一次文件夹外部按下检查中断，复跑和最终检查均通过 |
| `probe/windows.ps1` | 15 项通过。两个同名测试窗口完成快速划过、停留预览、两份 DWM 注册、指定卡片激活、释放、前台再点、外部点击、滚轮、最近窗口最小化后恢复、仅列表及关闭目标核对 |
| `probe/shell.ps1` | 5 项通过。临时配置保存并重读，主屏工作区与最大化示例窗口高度 1368 → 1440 → 1368。托盘开关未带出任务栏，结束后任务栏恢复可见，原来隐藏的桌面图标未变 |
| `probe/launch.ps1` 与 `--once` | 3 项启动检查通过。短时启动退出码 0，前后 `dock.txt` 和 `settings.txt` 哈希相同。随后恢复旧版进程 |
| `verify.ps1` 与示例截图 | 查看了主栏、状态区、各设置页、[悬停](dock-window.hover.png)、[更多](dock-window.more.png)和[同名窗口仅标题模式](dock-window.list.png)。示例图只渲染 TuckDock 自身，不截取屏幕或保存 DWM 源图像 |

**规范复查**　修正原始鼠标监听冲突，关闭动画后仍检查鼠标是否在主栏；连续滚轮在 300 毫秒内复用候选列表，动作前复核窗口和进程。普通点击始终重新查询。

**需求复查**　极窄时为「更多」预留一格，超出的工具也进入网格。文件夹点外判断排除其预览窗口，预览和文件夹共用缩放与淡入淡出。新增窄屏及预览点击保护测试。

**未实测**　真实重启登录、实体鼠标长时间悬停和跨窗口拖放、真实 QQ 通话与保存确认、预览 Esc 收起、受保护窗口的画面、多页切换和混合缩放。DWM 检查验证注册、更新与释放路径，未对实际合成画面进行像素比对。安装包、升级和卸载不在本次推送范围内。

**本地打包**　`publish.ps1` 生成 Preview 6 便携 ZIP，包内 4 个文件均与输入文件哈希一致。

## 2026-12-15 · P0 复审与最终本地复测

以下为主分支的开发记录，尚未发版。按提交核对的构建结果如下，运行截图见[主栏](dock-window.png)、[悬停](dock-window.hover.png)和[显隐选项](dock-window.desktop.png)。

| 代码 | 本地构建 | 单元测试 | 窗口检查 |
| --- | --- | --- | --- |
| `123a5d2` 登录显隐 | 通过 | `PASSED: 65  FAILED: 0` | 67 |
| `3d92f83` 悬停稳定性 | 通过 | `PASSED: 65  FAILED: 0` | 76 |
| `8015117` 两级弧线 | 通过 | `PASSED: 66  FAILED: 0` | 80 |
| `f82a84d` 复审修正 | 0 个警告、0 个错误 | `PASSED: 70  FAILED: 0` | 86 |

### 规范审查

- 初版悬停稳定性只加了窗口检查，缺少独立单元测试。复审补测微动阈值、对角移动、首尾容错、移出范围。构建与检查结果按阶段记录，远端检查按提交核对。
- 四处可维护性建议已处理。统一读取图像缩放和抬升，合并提示和上浮的距离计算，明确重试计数含义，拆分用户取消、退出和超时测试。

### 需求审查

1. 同次登录崩溃时，首次恢复若遇到 Explorer 未就绪会留下标记。复现后给恢复流程加了限次补试，恢复完成后不接管用户的操作。另测取消注销后能继续同步，原先的临时显示倒计时不会再隐藏任务栏。
2. 从左右两端越界一个逻辑像素时，原本会直接触发离开。已复现并修正为进入后才有边缘容错，点击位置不变。
3. 首轮实机验证使用内存偏好。复测先保存到临时目录，再新建设置对象从磁盘读取。真实主屏工作区和最大化测试窗口高度均为 1368 → 1440 → 1368。托盘面板开关期间任务栏保持隐藏，之前手动隐藏的桌面图标未变。
4. 新增透明 WPF 提示气泡打开时的缩放检查，用模拟窗口记录核对移开后新增和移除运行图标。尚未观察实体鼠标触发的气泡、长时微动或真实重启登录。

`probe/launch.ps1` 的重复请求、已有实例和显式启动三项检查通过。`--once` 在 Medium 权限下退出码为 0，运行前后布局和偏好文件哈希一致。

## 2026-12-15 · 开发中，主栏联动

- 默认强度下，原曲线未通过两级邻居检查。调整后 66 项单元测试和 80 项窗口检查通过。测试了三种模式、连续性、逐级衰减、折返和布局稳定性。
- [实际渲染](dock-window.hover.png)使用临时配置，图标 40、间距 10、缩放上限 150%、抬升 16。左右两级实测抬升约 9.77 和 3.56，中心实际放大至约 145%。另测图标 68、间距 2，在两格中间悬停时按文件夹底板宽度计算仍有至少 1 个逻辑像素的空隙。截图由 `probe/preview.ps1 -Exe <程序路径> -HoverShot <输出路径>` 生成。

## 2026-12-15 · 开发中，悬停稳定性

- 旧逻辑下，间隙中移动 0.8 个逻辑像素就改变缩放，移至图标上沿时自动隐藏也可能开始计时。两项检查均先失败，修复后 65 项单元测试和 76 项窗口检查通过。
- 用隔离窗口检查微动、离开缓冲、再次进入、列表刷新、气泡位置、上沿、快速折返和离开后复位。已查看主栏和动画设置截图。未用实体鼠标长时间扫动或观察真实气泡弹出。

## 2026-12-15 · 开发中，登录显隐

- 复现旧标记阻止新登录隐藏、Explorer 晚就绪无法补试。65 项单元测试和 67 项窗口检查通过。覆盖同次登录异常保护、未知时间、首次失败、重绘、超时、手动取消和退出恢复。
- 在 Windows 11 上读取本次登录时间。使用临时配置运行 `probe/shell.ps1`，从内存中的临时隐藏偏好进入实际的隐藏流程。工作区高度 1368 → 1440 → 1368，两个最大化测试窗口、原生托盘开关和退出恢复均符合预期。此前已隐藏的桌面图标保持原状。已查看[设置界面](dock-window.desktop.png)，截图仅供定位选项。未真正重启或注销电脑。

## Preview 5 已发布记录

下文记录 Preview 5 开发期间的检查，发布前复查为最终结果，后面的分项数字来自开发中间阶段。更早期的记录保留在 Git 历史中。

## 2026-12-14 · Preview 5 发布前复查

- Windows 11 普通权限运行。构建 0 警告、0 错误，`PASSED: 62  FAILED: 0`。WPF 检查 67 项。短时启动 `--once` 正常退出，退出码 0。
- 5 个现有游戏入口与 4 个通用图标样本全部居中。独立无窗口程序通过重复点击、关闭运行图标后优先复用、显式启动三项检查。
- 真实主屏工作区高度从 1368 扩展到 1440，已有和新建的最大化测试窗口均铺满。系统托盘面板开启和关闭期间任务栏没有弹出。检查后工作区恢复到 1368，桌面图标和任务栏恢复可见。主栏和状态区四组独立避让检查通过。
- 尚未验证 Windows 10、混合缩放、安装卸载、真实跨进程鼠标拖拽以及仅在托盘中运行的 Clash Verge。按键输入测试用模拟目标和真实 WPF 控件完成，未替用户操作其他软件。

| 功能 | 代码与测试 CI | 文档与截图 CI |
| --- | --- | --- |
| 图标 | [de2e3e7](https://github.com/theGu218/TuckDock/actions/runs/49240728473) | [38015bd](https://github.com/theGu218/TuckDock/actions/runs/49280241252) |
| 启动 | [142b5eb](https://github.com/theGu218/TuckDock/actions/runs/49281982117) | [18cdab7](https://github.com/theGu218/TuckDock/actions/runs/49282086781) |
| 悬停 | [0734358](https://github.com/theGu218/TuckDock/actions/runs/49282744534) | [ff98025](https://github.com/theGu218/TuckDock/actions/runs/49282838211) |
| 文件夹 | [5442e5d](https://github.com/theGu218/TuckDock/actions/runs/49284204734) | [92f3ab6](https://github.com/theGu218/TuckDock/actions/runs/49284467464) |

### 工程规范评审

对照 [开发规范](../CONTRIBUTING.md) 评审 Preview 4 到 `5442e5d` 的改动。以下项目已在 [a9eb91e](https://github.com/theGu218/TuckDock/actions/runs/49284866495) 复查。

1. 原文件夹改动只有窗口检查，缺少独立单元测试。已提取按键配对判断，覆盖空目标、内部、主栏、外部、左右键和跨窗口拖入。监听释放另有窗口检查。
2. 公共方法说明不完整。补上了鼠标监听注销说明和启动参数说明。
3. 单图标边界在界面和测试中不同。已统一使用最近图标的距离，补测间隙、边缘和超出范围的情况。
4. 新增的外部点击注释改为中文。

### 需求评审

对照 [Preview 5 当时的计划](https://github.com/theGu218/TuckDock/blob/v0.2.0-preview.5/docs/PLAN.md) 评审。未发现明显超范围改动。

1. 在资源管理器按下鼠标时就收起会妨碍拖入。已复现并修正，外部按下、内部松开保留文件夹。失焦时若鼠标仍按下，等待松开后判断。
2. 图标缓存按下一次取图刷新。升级重启自动重取，运行中另行修改快捷方式时，已绘制的主栏图标可能要等下一次刷新才更新。没有增加常驻文件轮询。
3. 智能模式默认识别 Clash Verge，其他后台应用可选优先复用。带参数的快捷方式保留原启动请求，避免错误地合并不同任务。

规范评审共 4 项，重点是补齐点外收起单元测试。需求评审共 3 项，重点是避免拖入前误关弹窗。

## 2026-12-14 · Preview 5 文件夹

- 旧版在点击 Dock 空白处时没有保存标题并收起。修复后 60 项单元测试和 65 项 WPF 检查通过，见 [示例文件夹](dock-window.folder.png)。
- 通过 WPF 路由事件检查点击未被拦截、改名后目标控件保留、菜单和拖拽保护、再次点击原图标开关。验证鼠标监听注册和释放，并模拟外部窗口句柄检查不切换焦点的情况。未逐一实点各类第三方窗口。

## 2026-12-14 · Preview 5 悬停动画

- 60 项单元测试、53 项窗口检查通过。比较不同时间步长的阻尼轨迹，验证折返时速度连续以及回落后停止。分别检查三种模式，指针经过间隙时相邻图标具有相同的放大比例，主栏和点击区域不移动。
- 复现并修正鼠标离开后刷新入口导致动画停留的问题。不同刷新率显示器上的主观手感仍待试用反馈。

## 2026-12-14 · Preview 5 启动协调

- `probe/launch.ps1` 使用独立的短时无窗口程序。连续三次请求只创建一个进程，关闭运行图标显示后仍能识别后台进程，选择显式启动可再创建一个。
- 只读检查现有 Clash Verge 快捷方式，目标路径匹配当前会话的进程。检查时存在一个可见窗口，未强行隐藏窗口或重复启动 Clash Verge。托盘模式提供提示与手动启动入口，无法保证所有第三方应用都能直接恢复隐藏窗口。
- 本机 57 项单元测试、48 项窗口检查通过。

## 2026-12-14 · Preview 5 快捷方式图标

- 用同一批已有快捷方式对比 Preview 4 和修复版。三枚异常图标在原 256×256 画布中只占边长的 27%～28%，修复后有效图案居中，占边长的 94%～100%。另外两枚正常图标保持 256×256。这里只读取图标，没有启动目标程序。
- 在 Windows PowerShell 的 STA 会话中执行 `& .\probe\icons.ps1 -Exe $exe -Path $files`，其中 `$files` 是样本路径数组。检查使用近似方形、应当铺满格子的图标。按有效像素包围框长边计算占比，并检查中心偏移和重复读取时的缓存复用。
- `tests/run-tests.ps1` 通过 54 项，覆盖保留正常留白、矩形内容居中、分辨率选择和失败回退。`probe/preview.ps1` 通过 47 项，包含临时快捷方式修改后的缓存刷新。构建无错误和警告。
- 下图由文件夹窗口自身渲染。四个通用示例分别使用 32、48、64 和 32 像素的 ICO 资源。原图只有 32 像素时，居中显示不能增加原始细节。

![文件夹中的四个快捷方式图标](dock-window.icons.png)
