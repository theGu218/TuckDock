# TuckDock 项目交接文档

> **交接日期**：2026-12-31  
> **当前正式版**：**`v1.5.1`**（紫蓝星云设置窗高对比纯白文字与顶部全宽拖动 `a427585`，Tag `v1.5.1`）  
> **技术栈**：C# 12 / WPF / `.NET Framework 4.8`（零第三方运行时依赖，AnyCPU / `Prefer32Bit=false`）  
> **仓库目录**：`D:\deepseek_harness\desktop\tuckdock`（分支 `main`，远端 [theGu218/TuckDock](https://github.com/theGu218/TuckDock)）

---

## 一、一分钟接手清单

1. **沟通与开发规则**：全流程简体中文、先讨论后动手、小步原子提交、证据先于断言；严禁在截图中暴露用户桌面或个人隐私。完整流程见 [开发规范（CONTRIBUTING.md）](../CONTRIBUTING.md)。
2. **先读核心文档**：
   - 交互与产品边界：[产品与交互约定（DESIGN.md）](DESIGN.md)
   - 代码模块定位：[源码导航（ARCHITECTURE.md）](ARCHITECTURE.md)
   - 已知待完善项：[已知问题（ISSUES.md）](ISSUES.md) · [版本路线图（ROADMAP.md）](ROADMAP.md)
   - 历史发布与实测证据：[更新日志（CHANGELOG.md）](../CHANGELOG.md) · [验证记录（VERIFICATION.md）](VERIFICATION.md) · [常见问题（FAQ.md）](FAQ.md)
3. **本机当前运行环境**：
   - 用户本机已通过标准安装版安装 TuckDock（`C:\Users\顾c\AppData\Local\Programs\TuckDock\TuckDock.exe`，开机自启已指向该路径）。
   - 用户个人数据目录：`%APPDATA%\TuckDock`（含 `dock.txt`、`settings.txt`、`Shortcuts`、`logs\tuckdock.log`）——**任何开发、清理或测试绝不可碰该目录**。
   - 用户日常开着 **Wallpaper Engine**（Windows 11 24H2/25H2 Raised Desktop 环境）与隐藏系统任务栏。

---

## 二、版本演进与当前全部核心能力（`v1.0.0` → `v1.5.1`）

| 版本 | 核心交付内容 | 关键提交 |
| --- | --- | --- |
| **`v1.0.0`** | 首个正式版：原生托盘 `∧` 按句柄缓存修复、双页签应用中心（滚轮/6大分类卡片/杂物净化/跨源目标去重）、全屏下沉修复与有窗快收/桌面慢收、主栏左移避让+逐级缩放+2×2叠放图标、Win11 零依赖卡片式设置、Chrome 无害来源参数合并、正式版 README 与独立 FAQ | `6288136` |
| **`v1.0.1`** | 权限策略修正：放行 `High` 级别（仅拦截 `Low`），对比 `explorer.exe` 级别（Administrator / 关 UAC 静默放行，单独提权时托盘温和提示），补全 `app.manifest` 的 `asInvoker` | `93fcb73` → `e92a770` |
| **`v1.1.0`** | 修复设置「关于与诊断」页复用控件导致的激活重建崩溃无响应并收敛 `Activated` 重建；新增后台自动检测更新（启动 4s + 每 12h）、四处小红点（托盘图标/状态区齿轮/设置侧栏/更新标题）、更新说明预览与应用内一键更新（带进度条、SHA-256 校验、自动区分安装版静默升级与便携版备份回滚） | `d5e0599`、`482c882` → `bf2b429` |
| **`v1.2.0`** | 合入社区贡献者 `@benanable` 的 PR #2（专属应用图标 `src/app.ico` + `src/app.png`）与 PR #5（桌面自动收录、Dock 文件夹内右键新建、拖入真实目录归档、桌面直属项安全移到回收站、右键菜单点外关闭）；补充归档安全护栏（禁止移走受保护目录与非桌面 `.exe` 本体） | `c452a8d`、`9b25c64` → `afb3673` |
| **`v1.2.1`** | 修复隐藏任务栏后全屏游戏/锁屏导致底部工作区被系统重置回 72px 留白的问题（`TaskbarWorkArea.EnsureReleased` 定时维持 + flag `area=` 去重）；改为优先通过 `explorer.exe` 外壳委托启动（`IShellDispatch2.ShellExecute`），避免启动的模拟器/游戏在任务管理器归组到 TuckDock 下 | `0cea664`、`1482e1a` → `8f59a5f` |
| **`v1.2.2`** | 桌面图标显隐升级为优先向 `SHELLDLL_DefView` 发送 Windows 原生 `WM_COMMAND 0x7402`（带 1s 超时与防误翻校验 + `RedrawWindow`），解决 Win11 24H2/25H2 + Wallpaper Engine 下 `WS_EX_LAYERED` 分层画布卡死无法复原及桌面空白处右键失灵问题 | `2c03f7d` → `959318e` |
| **`v1.3.0`** | 单窗口实时缩略图 + 悬停卡片无焦点全屏 DWM 实时预览浮层；状态栏分区域 Windows 风格右键菜单 + 齿轮改 Windows 设置并去齿轮红点；商店/MSIX 应用原生 AUMID 与同目录父子进程归并（根治 Steam/Steam++ 双图标）+ 激活兜底与管理员提权提示；可选「覆盖窗口时显示胶囊底板」开关（默认关闭，过滤 `WS_EX_TRANSPARENT` 穿透边框）；主栏应用图标右键关闭单/全部窗口 | `f1c99da` → `32077f7` |
| **`v1.3.1`** | 应用中心搜索自动隐藏同名失效灰条目、失效项降权并提供一键「清理失效项」；桌面拖入已固定图标支持跨分组智能移位，同位置或无效项取消静默 `Beep` 报错音并弹出清晰原因气泡提示（严格一功能一原子提交） | `fe7d3be`、`1037191` |
| **`v1.4.0`** | 状态栏呼出首帧前实时刷新时间与状态（常显 1 秒校对）；开始按钮改走任务栏原生 `SC_TASKLIST` 绕开管理员前台 UIPI 与游戏禁 Win 键并延后系统浮层至鼠标路由收尾；顶层窗口事件钩子实现 ~90ms 秒级响应（策略 1 悬停刷新与固定项原地更新）；Dock 局部增量更新与图标入退场/重排/小白点平滑过渡动效（方案 A）；由 GitHub Actions 自动打包发布 | `f7500ab`、`6fa42c4`、`de8c2ed`、`c6d1b82` |
| **`v1.4.1`** | 修复 `DockPanel.SlotFactor` 未带 `AffectsParentMeasure/Arrange` 导致新开图标重叠挤压与右缘裁切的问题，加固入场并发防打断与隐藏收尾；临时运行区改为按首次开启顺序稳定排列、新开应用追加最右 | `4560ac5`、`2a9ecbd` |
| **`v1.4.2`** | 核心代码轻量化精简（功能 100% 不变）：统一跨文件 Win32 声明与系统工具至 `NativeMethods.cs`；删除 5 个零调用死方法并合并 7 个超碎小文件（`src/` 67 → 61 文件，净减 873 行）；`AppSettings` 配置读写表驱动化；`SettingsTheme` 共用冻结画刷与控件工厂精简应用中心与设置页 UI 样板 | `aa35e8c` → `b1168b2` |
| **`v1.4.3`** | 单/多窗口点击一键最小化（冷却缩至 180ms + 多窗一键收起与恢复最近窗口）及同目录版本化启动器同名归并（微信 4.x 等）；接入 `RegisterShellHookWindow`（`HSHELL_FLASH`）实现零轮询新消息提醒（橙红发光圆角底板 + 右上角红橙未读角标 + 2 连轻跳，文件夹与 `+N` 同步）；新增隐藏态 2.6 秒自动探头 + 底边鼠标穿透呼吸光条（`EdgeAlertWindow`，全屏自动静默）及设置页三项独立开关 | `c798be3` → `1322445` |
| **`v1.5.0`** | 全新玻璃同源设置窗口（自绘标题栏玻璃窗壳 + 64px 竖 Dock 导航 + 发丝分组行 + 强调色跟随提亮 `AccentMath`）与外观/动画页顶部实时迷你 Dock 调音台预览（`SettingsPreviewDock`）；修复最大化窗口一键最小化后还原退化为窗口模式并支持多窗口对称一键还原（`MinimizedBatchTracker` + `GetWindowPlacement`）；主栏固定图标与运行中图标支持跟手浮起左右拖动、邻居实时让位排序与运行区左拖直固定（`DockDragMath` + `LiveDragState`），并修复外拖落入 8px 缝隙甩尾 | `51bbeb1` → `22bd67b` |
| **`v1.5.1`** | 设置窗口升级为纯 WPF 离线自绘冻结缓存的「紫蓝星云」星河不透明实底（彻底解决 Win11 无效模糊导致的透底难读问题），全面提亮纯白主标题/雪白说明小字与次级控件描边，并修复顶部标题栏仅左上角可拖动的问题（整条 38px 标题栏全宽可拖） | `a427585` |

---

## 三、关键防回归红线与工程约定

改代码时**务必守住**以下已踩过的坑：

1. **禁止跨 `SettingsWindow.Build()` 复用 UI 控件字段**：控件实例必须每次在页构建函数里新建，状态用纯数据字段保存，否则窗口 `Activated` 重建时会触发 WPF `InvalidOperationException`（逻辑父冲突）导致程序无响应崩溃。
2. **设置窗口「桌面与任务栏」页高度受 `probe/preview.ps1` 检查约束**：新增设置项时注意保持紧凑布局，不能破坏既有探针。
3. **绝对不要引入第三方 UI 库或额外运行时依赖**：保持纯 `net48` 零依赖；安装版与便携版单文件分发结构不变（便携 ZIP 固定 4 文件：`TuckDock.exe`、`TuckDock.exe.config`、`README.md`、`LICENSE`）。
4. **桌面/任务栏显隐与磁盘操作安全**：
   - 必须通过 `VisibilityController` 三层保护；
   - 桌面删除与归档必须经过 `DesktopDeleteGuard`（`CanDelete` / `CanArchiveSource`）；
   - 应用启动优先走 `ItemLauncher.TryOpenViaExplorer`（`explorer.exe` 外壳委托），失败才回退 `Process.Start`。
5. **仓库未跟踪文件勿误提交**：工作区中长期保留的两个本地脚本 `probe/import-flow.ps1`、`probe/import-real.ps1` 不要 `git add` 或删除。

---

## 四、本机环境与发版避坑备忘录

| 项目 | 真实路径 / 避坑要点 |
| --- | --- |
| **.NET SDK** | 已安装 `.NET SDK 10.0.405`（PowerShell 5.1 环境，不用 `&&`/`||`） |
| **Inno Setup 7** | 安装在 **`D:\Inno Setup 7\ISCC.exe`**（不在 `C:\Program Files`） |
| **低完整性目录陷阱** | 仓库目录 `D:\deepseek_harness\desktop\tuckdock` 继承了 `Low Mandatory Level`。直接编到 `bin\` 或直接运行 `dist\` 下的 `setup.exe` 会报 `0x80131515` 或初始化失败（退出码 1）。**务必设置 `$env:TUCKDOCK_OUTPUT` 到 `%TEMP%` 或 `%LOCALAPPDATA%` 下**再跑构建、探针或试装，跑完清理临时目录。 |
| **`probe/preview.ps1` 管道死锁** | 该探针**不能用 `Start-Process -RedirectStandardOutput` 重定向管道**，否则会挂死；应改为在子脚本内用 `*>` 写文件并加超时保护。 |
| **GitHub Release 发布通道** | **首选自动化**：已新增 [.github/workflows/release.yml](../.github/workflows/release.yml)，推送 `v*` 标签即可在云端 `windows-latest` 自动校验版本、跑全套单测、用 Inno Setup（缺简体中文包时自动拉取官方 `ChineseSimplified.isl`）编 `setup.exe`、生成 `portable.zip` 与双行 `SHA256SUMS.txt`、截取 `CHANGELOG.md` 说明并发布 GitHub Release（也支持 Actions 页面手动 `dry_run=true` 演练）。若需本机手动兜底发布：API 创建 Release 用 PowerShell UTF-8 JSON（`Expect100Continue = $false` + TLS 1.2，token 从 `git credential fill` 获取），上传与回下载用 `curl.exe --http1.1 --ssl-no-revoke`。 |
| **打包顺序（极重要）** | `publish.ps1` 会把 `dist\TuckDock-<ver>-*.{zip,exe}` 全部算进 `SHA256SUMS.txt`，所以**必须先编译 `installer.iss` 生成 `setup.exe`，再运行 `publish.ps1`**，这样清单才会同时包含 ZIP 和 EXE 两行。 |
| **CI 触发与查询** | 纯文档改动不触发 CI；查询特定提交 CI 务必使用 `?head_sha=<full-sha>`，不要只看 `?per_page=3`。 |

---

## 五、常用本地构建、测试与发版命令

```powershell
# 1) 隔离 Medium 完整性目录编译 + 150 项单元测试
$tmp = Join-Path $env:TEMP 'TuckDock-dev-check'
$env:TUCKDOCK_OUTPUT = $tmp
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-tests.ps1   # 当前基准：PASSED: 150  FAILED: 0

# 2) 核心窗口 UI 探针（不碰用户真实桌面与配置）
$exe = Join-Path $tmp 'TuckDock.exe'
& $exe --integrity                                                          # 期望：integrity=Medium
powershell.exe -NoProfile -STA -File .\probe\settings-modal.ps1 -Exe $exe   # 15/15 PASS
powershell.exe -NoProfile -STA -File .\probe\settings.ps1 -Exe $exe         # 13/13 PASS
powershell.exe -NoProfile -STA -File .\probe\catalog.ps1 -Exe $exe          # 25/25 PASS
powershell.exe -NoProfile -STA -File .\probe\launch.ps1 -Exe $exe           # 4/4 PASS（含 explorer 父进程校验）
powershell.exe -NoProfile -STA -File .\probe\keyclick.ps1 -Exe $exe         # 3/3 PASS
# preview.ps1（95/95 PASS）请在子脚本内重定向 *> 文件运行，避免管道阻塞

# 3) 正式发版打包顺序（对齐 TuckDock.csproj 与 installer.iss 版本且 CI 绿灯后）
& 'D:\Inno Setup 7\ISCC.exe' "/DBuildDir=$tmp" .\installer.iss
powershell -NoProfile -ExecutionPolicy Bypass -File .\publish.ps1
```

> 涉及真实桌面与任务栏的 `probe/shell.ps1`、`probe/visibility.ps1` 仅在用户主动退出 TuckDock 且桌面与任务栏均可见时手动执行。

---

## 六、后续可选迭代方向（供新窗口参考）

- **真实实机补测矩阵**（见 [ISSUES.md](ISSUES.md)）：Windows 10 环境、多屏混合 DPI 缩放、真实重启/注销登录后自动隐藏与自启动旧路径修正、更多独占全屏游戏兼容性。
- **体验打磨**：桌面自动收录 / 新建菜单（`v1.2.0` 社区功能）长期实机使用后的细节微调；首枚慢路径图标异步化与长时空闲内存观测；英文界面细节对齐。
- **工程与分发**：评估代码签名方案（如 SignPath Foundation 开源免费签名）与提交 WinGet 包源，减少首次运行 SmartScreen 提示。
