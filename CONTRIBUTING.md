# 开发规范

本文档规定本项目每次更新需要完成的步骤，以及提交、验证、发布的约定。

## 一、每次更新的标准流程

每个功能或修复按下面五个阶段推进。交互约定见[产品与交互约定](docs/DESIGN.md)，实测结果写入[验证记录](docs/VERIFICATION.md)。

### 1. 开工前

| 动作 | 要求 |
|---|---|
| 明确目标 | 一句话说清这次改什么 |
| 明确验收标准 | 写成可检查的条件，能对照验证 |
| 影响分析 | 列出会修改的文件（代码 / 测试 / 文档 / 配置） |
| 拆分步骤 | 大功能拆成小步骤，一次只做一个 |

验收标准不明确、影响范围不清楚时，不动手。

### 2. 开发

| 动作 | 门槛 |
|---|---|
| 编写功能代码 | 能编译通过 |
| 同步编写单元测试 | 功能与测试同时完成，不事后补 |
| 更新文档 | README 功能清单、CHANGELOG、代码注释 |

### 3. 本地验证（三项全过才算完成）

在仓库根目录使用 .NET SDK 10。默认输出到 `bin`。若工程目录继承低完整性标签，先在当前 PowerShell 窗口设置 `$env:TUCKDOCK_OUTPUT = Join-Path $env:USERPROFILE 'Downloads\TuckDock-dev'`，再执行构建。

```powershell
# 1) 编译
powershell -ExecutionPolicy Bypass -File .\build.ps1
# 期望输出：BUILD OK: bin\TuckDock.exe

# 2) 单元测试
powershell -ExecutionPolicy Bypass -File .\tests\run-tests.ps1
# 期望输出：PASSED: N  FAILED: 0

# 3) 运行截图
powershell -ExecutionPolicy Bypass -File .\verify.ps1
# 期望输出：SHOT SAVED: docs\dock-window.png
```

截图必须自己打开确认功能是否正确，不能只看命令成功。

#### 窗口和实机检查

先退出正在使用的 TuckDock。正常运行的完整性级别应为 `Medium`。窗口探针使用临时配置，`--once` 会启动实际程序并在短时间后退出。

```powershell
$outputDir = if ($env:TUCKDOCK_OUTPUT) { $env:TUCKDOCK_OUTPUT } else { '.\bin' }
$exe = Join-Path $outputDir 'TuckDock.exe'
& $exe --integrity | Out-String
powershell.exe -NoProfile -STA -File .\probe\preview.ps1 -Exe $exe
powershell.exe -NoProfile -STA -File .\probe\launch.ps1 -Exe $exe
Start-Process -FilePath $exe -ArgumentList '--once' -Wait -WindowStyle Hidden
```

可选的 `probe/visibility.ps1` 使用独立测试目录，会短时操作真实桌面和任务栏。仅在两者均可见且程序已退出时运行，参数与 `probe/preview.ps1` 相同。

另有两项交互检查，参数同上。运行 `probe/shell.ps1` 会短暂隐藏、恢复主屏任务栏并开关原生托盘面板。运行 `probe/avoidance.ps1` 需要无遮挡的测试区域，鼠标请离开屏幕底部。可用 `-Offset` 将测试窗口水平平移到空闲区域，单位为逻辑像素。

### 4. 提交与推送

每步固定 **2 个 commit**，**分开 push**，让每个 commit 都单独经过 CI 验证。

**commit 1：代码 + 测试**
```
feat: 功能名称（简短说明）
```

**commit 2：文档 + 证据**
```
docs: 功能名称的验证截图与说明
```

例外：纯文档、纯配置的改动可以只提交 1 个 commit。

**原子提交硬规则（2026-12-16 增补，因 preview.8 跨块合并提交导致回滚困难与两次 CI 红）：**

1. 一个功能块 = 一个代码 commit（**含该块自己的测试/探针**）+ 一个文档证据 commit；禁止把多个功能块合并成一笔代码提交。
2. 每笔 push 后 CI 绿才开始下一块；红灯立即修复，不得带着红灯继续堆改动。
3. 发布（tag + 产物）不构成临时合并拆分的理由；赶发布时宁可少发一块，也不合并块。
4. 累积单文件（tests/TestRunner.cs、CHANGELOG.md、docs/VERIFICATION.md）按块追加对应 hunk 提交，不做整文件一次性提交。
5. 共享文件（如 DockWindow.cs、SettingsWindow.cs、AppHost.cs）被多块触碰时，各块只提交自己的成员/hunk，提交信息注明块名。
6. 已发布的历史不重写；需要细粒度回滚能力时，用定向还原或行为开关，而不是 rewrite 公开 tag。

### 5. CI 验证

每次 push 后必须等 GitHub Actions 跑完并确认 **success**，才算这一步完成。

[GitHub Actions](https://github.com/theGu218/TuckDock/actions) 执行构建、单元测试、免安装包校验和产物上传。[工作流](.github/workflows/ci.yml) 按路径触发。纯文档提交不会自动触发，推送后手动运行 CI 并核对提交号。窗口与实机检查仍需单独执行。

CI 红灯时立即修复，不能以「本地是好的」为由跳过。

## 二、每次更新必须的交付物

- [ ] `BUILD OK` 的原始输出
- [ ] 单元测试 `PASSED: N  FAILED: 0` 的原始输出
- [ ] 功能截图（放在 `docs/`）
- [ ] 代码与文档的提交号，纯文档或纯配置按上面的例外记录
- [ ] CI success 链接
- [ ] 一段说明：做了什么 / 如何对照验收标准 / 怎么验证

## 三、红线（触犯即停止）

1. 编译失败或测试有 `FAILED` 时，不允许提交。
2. 截图中功能不正确（窗口没出现、图标没显示、布局错乱）时，先修复再提交。
3. CI 为红灯时，不允许汇报「完成」。
4. 不允许仅凭「应该没问题」下结论，必须有截图或命令输出作为证据。
5. 不允许在截图中包含用户桌面、浏览器或其他隐私内容。

## 四、提交信息规范

| 前缀 | 用途 |
|---|---|
| `feat:` | 新增功能 |
| `fix:` | 修复缺陷 |
| `docs:` | 文档、截图 |
| `test:` | 测试相关 |
| `refactor:` | 重构（不改变行为） |
| `chore:` | 构建、配置、依赖 |
| `ci:` | CI 配置 |

## 五、版本与发布

版本号采用语义化版本 `主版本.次版本.修订号`：

| 情形 | 示例 |
|---|---|
| 修复缺陷 | `0.1.0` → `0.1.1` |
| 新增功能（兼容） | `0.1.x` → `0.2.0` |
| 不兼容变更 | `0.x` → `1.0.0` |

发布前核对代码、测试、计划、README 和 CHANGELOG。确认发布范围、版本和上一版回退方式后再发布。

1. 对齐 `TuckDock.csproj`、`installer.iss` 中的应用版本与数字版本，更新下载链接和更新日志中的版本及日期。
2. 确认本地与远端提交一致、该提交 CI 通过、实机验收结果已记录。用同一提交构建并核对产物版本。
3. 生成免安装包、安装包和 SHA-256 清单，检查包内文件。将版本标签指向已验证的提交。
4. 用更新日志撰写 Release，预发布版本标记为 Pre-release。核对附件名称、大小、下载地址和校验值。

生成免安装包时运行 `.\publish.ps1`，它会逐项校验 ZIP 内的内容。生成安装包需要 Inno Setup（本地可用 Inno Setup 7；自定义输出目录时为编译器传入 `"/DBuildDir=$env:TUCKDOCK_OUTPUT"` 和 `installer.iss`）。

项目已配置 [.github/workflows/release.yml](.github/workflows/release.yml) 自动发布工作流：版本与更新日志对齐推送且 CI 绿灯后，直接创建并推送 `v<主.次.修订>` 标签即可在云端全自动编译、单测、打包安装包与便携版、生成双行 `SHA256SUMS.txt` 并发布 GitHub Release；正式打标签前也可在 GitHub Actions 页面以 `dry_run=true` 手动演练。

## 六、代码约定

- 语言：C# 12，目标框架 `net48`（产物在使用者机器上零依赖）
- 构建：.NET SDK 10 + `dotnet build`，不再手写 csc 命令
- 可用现代语法（`?.`、`$""`、`nameof`、集合表达式、`switch` 表达式等）
- 注意 WPF 与 WinForms 存在同名类型（`MouseEventArgs`、`DragEventArgs`、`DataFormats`），
  主程序不启用 `UseWindowsForms`，需要时用 using 别名隔离
- 源文件使用 UTF-8 编码
- 中文注释与界面文案直接用中文，不额外做转义处理
- 公共方法写明用途与参数含义
- 不提交 `bin/`、`obj/`、`data/`、测试临时目录与任何 exe 产物

## 七、目录说明

```
build.ps1            编译脚本
verify.ps1           验证脚本（自渲染截图）
src/                 源码
  Program.cs         入口
  AppHost.cs         应用启动与截图逻辑
  Models/            数据模型
  Services/          图标提取、配置读写
  Views/             界面
tests/               单元测试
docs/                截图与验证记录
probe/               窗口检查、实机验证和早期技术实验
```
