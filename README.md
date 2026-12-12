<div align="center">

<img src="assets/icons/explorer-tabs-a.svg" width="96" alt="ExplorerTabs logo" />

# ExplorerTabs

**把 Windows 文件资源管理器变成带标签页的浏览体验。**

每个标签都是一个真实存活的 Explorer 窗口——切换标签只调整布局与显隐，不重新导航目录、不注入 DLL、不结束 `explorer.exe`。

[![GitHub Release](https://img.shields.io/github/v/release/zouv/explorer-tabs?style=flat-square)](https://github.com/zouv/explorer-tabs/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2B%20x64-0078D6?style=flat-square)](#系统要求)
[![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?style=flat-square)](#系统要求)
[![Status](https://img.shields.io/badge/status-experimental-orange?style=flat-square)](#安全模型与已知限制)

[下载最新版本](https://github.com/zouv/explorer-tabs/releases/latest) · [快速开始](#快速开始) · [功能特性](#功能特性) · [常见问题](#常见问题) · [参与贡献](#参与贡献)

</div>

![ExplorerTabs 主界面](assets/screenshots/main-window.png)

> 离屏渲染截图：4 个标签的单行模式。文件区域为测试用空白，不含真实文件信息。

---

## 目录

- [为什么选择 ExplorerTabs](#为什么选择-explorertabs)
- [功能特性](#功能特性)
- [截图](#截图)
- [系统要求](#系统要求)
- [快速开始](#快速开始)
- [使用指南](#使用指南)
- [快捷键](#快捷键)
- [设置与数据](#设置与数据)
- [安全模型与已知限制](#安全模型与已知限制)
- [从源码构建](#从源码构建)
- [构建命令 manager.sh](#构建命令-managersh)
- [打包](#打包)
- [项目结构](#项目结构)
- [常见问题](#常见问题)
- [参与贡献](#参与贡献)
- [反馈与支持](#反馈与支持)
- [文档](#文档)
- [许可证](#许可证)

---

## 为什么选择 ExplorerTabs

较新的 Windows 11 已内置资源管理器标签页，但 Windows 10 及大量既有 Shell 工作流仍然缺少统一的标签体验。ExplorerTabs 不实现自己的文件浏览视图，而是把**已经存在的真实 Explorer 窗口**组织成标签：

- **保留原生能力**：地址栏、目录树、文件视图、右键菜单、拖放、预览与第三方 Shell 扩展全部照旧。
- **不注入、不替换**：不注入 DLL，不结束 `explorer.exe`，不修改 QTTabBar，也不复制其 GPL 源码。
- **可回退**：默认实验性嵌入模式；遇到兼容性问题可回退到更保守的顶层窗口分组模式。
- **精确操作**：关闭标签只向目标 HWND 发送 `WM_CLOSE`，不会波及其它 Explorer 窗口。

> ExplorerTabs 是**实验性项目**，适合愿意承担一定风险、并了解 Windows Shell 边界的用户。它不是生产级窗口管理器。

## 功能特性

### 标签与窗口

- **真实标签页**：每个标签对应一个原生 Explorer 窗口，浏览状态、选择项与导航历史保持原样。
- **拖动排序与重命名**：支持拖动调整顺序、重命名、恢复名称、多行标签与横向滚动。
- **悬停关闭**：鼠标悬停标签显示关闭按钮，右键菜单提供收藏、重命名、分离等操作。
- **精确关闭与分离**：关闭只请求目标窗口关闭；分离后窗口恢复为独立 Explorer。

### 新建与导航

- **多种新建方式**：新建标签、<kbd>Ctrl</kbd>+<kbd>T</kbd>、复制当前目录，或在标签右侧新建。
- **加入已有窗口**：从“加入窗口”菜单选择已有 Explorer 窗口加入，也可一次加入全部窗口；程序不会自动捕获任何窗口。
- **重新打开最近关闭**：恢复最近关闭的标签目录（含“此电脑”）。

### 工作空间

- **会话保存与恢复**：自动保存会话，支持显式追加恢复；恢复过程显示进度、重试原因与结果摘要。
- **收藏目录与标签组**：收藏常用目录、保存标签组，直接点击打开，编辑集中到管理界面。
- **标签搜索与命令面板**：快速跳转到已打开的标签或执行命令。

### 界面与窗口

- **浏览器式界面**：无独立标题栏，标签与最小化 / 最大化 / 关闭同栏；工具栏空白处可拖动窗口。
- **窗口记忆**：正常退出后保留最后普通尺寸与最大化状态；最小化或隐藏不会覆盖保存尺寸。
- **设置与目录预设**：左导航设置面板；新建标签默认目录支持用户目录、此电脑、文档、下载与自定义选择。

### 快捷键与托盘

- **可配置快捷键**：23 个操作可重绑或禁用，只在宿主 / 当前受管 Explorer 前台生效。
- **Ctrl+数字定位**：右键标签选择“标记快捷键”并指定 0–9，页签文件夹图标中心会显示同色系深色编号；按 Ctrl+1–9 / Ctrl+0 跳到对应标记。一个数字只对应一个标签，关闭标签后标记自动移除；未标记的数字不会跳转。数字命令可在设置中重绑。
- **全局快捷键与托盘**：可设置系统级组合键呼出或切后台；默认最小化并保留任务栏。开启“隐藏到系统托盘”后托盘图标常驻，关闭窗口或快捷键切后台都会隐藏到托盘而不退出。

### 安全与恢复

- **接管前持久化**：先写入恢复日志再接管窗口，失败时回滚。
- **按需退出**：默认 X / <kbd>Alt</kbd>+<kbd>F4</kbd> 关闭全部标签后退出；开启“隐藏到系统托盘”时改为隐藏到托盘，可从托盘或再次启动恢复。也可“退出并保留窗口”，将标签恢复为独立 Explorer。
- **两种模式**：默认实验性嵌入模式，可回退到顶层窗口分组模式。

## 截图

| 单行标签 | 多行标签 |
|:---:|:---:|
| ![单行标签](assets/screenshots/main-window.png) | ![多行标签](assets/screenshots/multi-row.png) |

> 截图为离屏渲染，文件区域为测试用空白，不含真实文件信息。

## 系统要求

| 项目 | 要求 |
|---|---|
| 操作系统 | Windows 10 1703+ x64（开发 / 测试机为 Windows 10 22H2 19045；其他版本未验收） |
| 运行时 | .NET Framework 4.8（Windows 10 / 11 通常已内置） |
| 权限 | 普通用户即可，无需管理员权限 |
| 安装 | 免安装，解压后双击即可 |

## 快速开始

从 [GitHub Releases](https://github.com/zouv/explorer-tabs/releases/latest) 下载：

| 文件 | 说明 |
|---|---|
| `ExplorerTabs_<版本>_x64-setup.exe` | 安装版（per-user，无需管理员权限） |
| `ExplorerTabs_<版本>_x64-unpack.zip` | 免安装版（解压后双击运行） |
| `SHA256SUMS.txt` | 上述附件的 SHA-256 校验值 |

安装版安装到 `%LOCALAPPDATA%\Programs\ExplorerTabs`，提供开始菜单 / 可选桌面快捷方式与卸载入口，卸载保留用户数据；免安装版解压后双击 `ExplorerTabs.exe` 即可运行。

> Debug 版（含 PDB、构建日志与 `build-info.txt`）只在本地 `dist\dev\` 产出用于排障，不随 GitHub Release 上传。

> **从旧版本升级**：若旧版本仍在运行，请先在旧版中分离全部窗口并正常退出，再启动新版。新旧版本共用同一单实例标识，不能同时接管窗口。

## 使用指南

1. **谨慎选择首个窗口**：不要用有未完成复制、移动、删除等重要操作的 Explorer 窗口做首轮测试。
2. **加入窗口**：启动后点 **＋ 新建标签**，或点 **加入窗口** 从菜单选择窗口（底部 **选择窗口…** 可批量选择）。程序不会自动捕获任何窗口。
3. **管理标签**：标签可拖动排序；悬停后点右侧 **×** 关闭，或右键收藏、重命名、恢复名称或分离。
4. **退出**：右上角 **X**、<kbd>Alt</kbd>+<kbd>F4</kbd> 或 **应用菜单 → 关闭所有标签并退出** 会关闭标签的 Explorer 窗口；若要保留独立窗口，请使用应用菜单、分离菜单或托盘里的 **退出并保留窗口**。

## 快捷键

| 快捷键 | 操作 |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>T</kbd> | 新建标签 |
| <kbd>Ctrl</kbd>+<kbd>W</kbd> | 关闭当前标签的 Explorer（非分离） |
| <kbd>Ctrl</kbd>+<kbd>P</kbd> / <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>P</kbd> | 标签搜索 / 命令面板 |
| <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>T</kbd> | 重新打开最近关闭的标签目录（含“此电脑”） |
| <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>D</kbd> | 复制当前标签目录 |
| <kbd>Ctrl</kbd>+<kbd>Tab</kbd> / <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Tab</kbd> | 下一 / 上一标签 |
| <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>8</kbd> / <kbd>Ctrl</kbd>+<kbd>9</kbd> / <kbd>Ctrl</kbd>+<kbd>0</kbd> | 第 N 个 / 第 9 个 / 最后一个标签 |
| <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>R</kbd> | 重命名当前标签（<kbd>F2</kbd> 保留给 Explorer） |
| <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>S</kbd> | 保存当前会话 |
| <kbd>Ctrl</kbd>+<kbd>,</kbd> | 设置 |

全部快捷键可在 **设置 → 快捷键** 中重绑或留空禁用；重复组合不能保存。全局快捷键默认停用，同页可启用并选择是否切后台隐藏到托盘。

## 设置与数据

为兼容已有版本，程序继续使用旧版数据目录与单实例标识：

```text
%LOCALAPPDATA%\ExplorerTabHost\
├── host.log          运行日志（可能包含目录路径）
├── recovery.json     窗口恢复日志
├── settings.json     设置与快捷键
└── workspace.json    会话、收藏与标签组
```

- **不要删除仍有未恢复窗口的 `recovery.json`。**
- 不自动迁移或覆盖旧版设置、会话、收藏、标签组与恢复数据。
- 新旧版本共用 `Local\ExplorerTabHost.<用户>` 互斥标识，不能同时接管窗口。
- 分享日志或诊断包前，请先检查其中的目录路径等敏感信息。

## 安全模型与已知限制

ExplorerTabs 是实验性项目，**不是生产级窗口管理器**。

- **跨进程嵌入的边界**：嵌入模式通过跨进程 `SetParent` 调整真实 Explorer 窗口。Shell 未必能正确适应所有焦点、拖放与 DPI 语义；仅在 Explorer 为较低 DPI awareness、宿主为 PerMonitor/PerMonitorV2 且双方有效 DPI 相同时允许嵌入，其他情况仍拒绝并提示使用顶层分组模式。跨进程 `SetParent` 可能让子窗口进程的 DPI awareness 被 Windows 重置。
- **只关闭目标窗口**：关闭标签只请求目标临时窗口关闭，不结束 `explorer.exe`，也不操作其他 Explorer 窗口。
- **恢复不是万能的**：接管前先写恢复日志；关闭 / 分离、失败回滚与部分事故恢复有保护，但**硬退出、进程被杀或 Explorer 崩溃不是完全可恢复的**。
- **快照身份校验**：恢复快照包含 HWND、PID、线程 ID、进程启动时间、窗口类、样式与布局；启动恢复前会重新核对身份，但不消除所有句柄重用竞态。
- **尚未实现**：自动接管、任务栏统一、跨宿主拖标签、完整浏览历史恢复、看门狗。
- **零闪现不保证**：新建标签时 Shell 激活瞬间仍可能短暂显示独立窗口。
- **不抢焦点**：不会伪造前台权限，也不会用 `AttachThreadInput` 强行抢焦点。

## 从源码构建

需要 .NET SDK 与 .NET Framework 4.8 Developer Pack。项目不依赖第三方 NuGet 包。

```powershell
# 构建并运行基础检查
powershell -ExecutionPolicy Bypass -File scripts/build.ps1

# 完整安全自动检查（不启动真实 Explorer / 交互宿主 / 全局钩子）
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 `
  -NativeSmoke -CrossProcessSmoke -TabUiSmoke -CreationUiSmoke -WorkspaceUiSmoke
```

测试是独立 console runner，不是 `dotnet test` / xUnit。默认构建输出到 `.runtime\build\ExplorerTabs-dev`（已 gitignore）；可用 `-OutputDirectory` 指定其他位置。

Git Bash 入口：

```bash
bash manager.sh build      # 构建 + 基础检查
bash manager.sh test       # 完整安全自动检查
bash manager.sh package    # 打包
bash manager.sh check-docs # 文档机械体检
```

## 构建命令 manager.sh

所有命令通过 `sh manager.sh <命令>` 执行（Windows 用 Git Bash），与 `sh manager.sh help` 一致：

| 命令 | 说明 |
|---|---|
| `build` | 构建 Debug / Release 产物 |
| `test` | 完整安全自动检查（不启动真实 Explorer / 交互宿主 / 全局钩子） |
| `package` | 打包免安装 zip、per-user setup 到 `dist/` |
| `run` | 启动已打包的免安装版（显式交互，仅用户要求时） |
| `check-docs` | 文档体系机械体检 |
| `help` | 显示本帮助 |

Windows 批处理入口（与 `manager.sh` 对应）：

```bat
build.bat    :: 构建 + 基础检查
test.bat     :: 完整安全自动检查
verify.bat   :: 警告即错误构建 + 完整安全检查 + 文档体检
package.bat  :: 打包（检测到运行中宿主时先询问，输入 Y 才关闭）
run.bat      :: 手动启动 dist\release\unpack（run.bat dev 启动开发快照）
dev.bat      :: 构建后直接启动开发快照（检测到运行中宿主时直接强制关闭）
clean.bat    :: 清理 bin / obj / .runtime（保留 dist 与 artifacts）
ci.bat       :: clean -> verify -> package
```

`clean.bat` 不会结束运行中的宿主；`dev.bat` 检测到运行中的 ExplorerTabs 时直接强制关闭后继续构建 / 启动；`run.bat` 仅用于你手动启动真实交互宿主。

## 打包

```bat
package.bat
```

版本号单一来源是 `Directory.Build.props` 的 `<Version>`。产物：

| 路径 | 内容 |
|---|---|
| `dist\dev\ExplorerTabs_<版本>_x64-unpack-debug.zip` | Debug + PDB + 构建日志 + `build-info.txt`，zip 内有同名顶层目录；仅本地排障，不上传 Release |
| `dist\release\unpack\` | Release 免安装可运行目录（不含 PDB，含 README 与截图资源） |
| `dist\release\ExplorerTabs_<版本>_x64-unpack.zip` | 从 `unpack` 内部打包，解压后 exe 直接在 zip 根下 |
| `dist\release\ExplorerTabs_<版本>_x64-setup.exe` | Inno Setup per-user 安装包，从 `unpack` 目录生成 |

打包先在唯一暂存目录校验程序集版本与 zip 内容，成功后事务更新 `dist\dev` / `dist\release`，失败回滚；仅清理本次暂存目录，历史包与其他暂存目录保留。生成 per-user `setup.exe`（Inno Setup 6）与免安装 zip；若检测到运行中的 ExplorerTabs，会列出进程并询问，只有输入 `Y` 才关闭宿主（先尝试正常关闭，12 秒后仍未退出则强制结束）并继续，其它输入取消；不会擅自终止宿主或操作用户 Explorer。

## 项目结构

```text
src/ExplorerTabs.App/     WinForms 界面、窗口外壳、Shell COM 后端
src/ExplorerTabs.Core/    生命周期、恢复、会话库、策略与 Win32 封装
tests/ExplorerTabs.Tests/ 独立测试 runner、fake Shell、隐藏 UI 与原生 stub
scripts/                  构建与打包脚本
assets/                   图标、截图与嵌入资源
docs/                     使用说明、技术栈与历史验证记录
```

更细的代码入口与链路见 [ARCHITECTURE.md](ARCHITECTURE.md)。

## 常见问题

<details>
<summary><strong>ExplorerTabs 会自动接管我的 Explorer 窗口吗？</strong></summary>

不会。程序启动后只显示自己的宿主窗口，必须由你通过 **＋ 新建标签** 或 **加入窗口** 显式选择窗口；不会按标题、最新窗口或进程自动猜测。
</details>

<details>
<summary><strong>关闭标签会结束 explorer.exe 吗？</strong></summary>

不会。关闭只向目标 Explorer 窗口的 HWND 发送 `WM_CLOSE`，不结束 `explorer.exe` 进程，也不操作其他 Explorer 窗口。
</details>

<details>
<summary><strong>支持 Windows 11 吗？</strong></summary>

支持 Windows 10 1703+ x64，开发与测试主要在 Windows 10 22H2 进行。Windows 11 理论上可用，但尚未逐版本验收；较新的 Windows 11 已自带资源管理器标签页，可按需选择。
</details>

<details>
<summary><strong>需要管理员权限吗？</strong></summary>

不需要。普通用户即可运行；程序不会提升权限，也不会接管以更高权限运行的 Explorer 窗口。
</details>

<details>
<summary><strong>新旧版本可以同时运行吗？</strong></summary>

不能。所有版本共用 `Local\ExplorerTabHost.<用户>` 单实例标识。升级前请先在旧版中分离全部窗口并正常退出。
</details>

<details>
<summary><strong>为什么不用单文件浏览视图？</strong></summary>

单视图需要自行实现文件浏览、图标、右键菜单与 Shell 扩展，容易与原生 Explorer 行为不一致。ExplorerTabs 复用真实 Explorer 窗口，尽可能保留系统原生体验。
</details>

<details>
<summary><strong>数据存在哪里？可以删除吗？</strong></summary>

数据位于 `%LOCALAPPDATA%\ExplorerTabHost\`。普通设置与日志可以清理，但**不要删除仍有未恢复窗口的 `recovery.json`**；删除前请先确认没有待恢复的会话。
</details>

## 参与贡献

欢迎提交 Issue 与 Pull Request。较大的功能或行为调整，建议先开 Issue 讨论范围，避免方向不一致。

- **保持改动聚焦**：一个 PR 解决一个问题，遵循现有命名、目录与注释风格。
- **先跑验证**：提交前执行 `verify.bat`（或 `bash manager.sh test` + `bash manager.sh check-docs`）。
- **UI 改动附截图**：涉及界面 / 交互的改动，请附上前后对比截图或复现步骤。
- **不要提交敏感信息**：个人路径、用户名、密钥、日志与本地配置一律不要入库。
- **真实 Shell 需人工验证**：fake Shell 与离屏测试不能替代真实 Explorer 的手工确认，请在 PR 中说明验证范围。

## 反馈与支持

问题、建议与真机反馈请通过 [GitHub Issues](https://github.com/zouv/explorer-tabs/issues) 提交。请附上：

- Windows 版本与 DPI 缩放；
- 使用的模式（嵌入 / 顶层分组）与复现步骤；
- 期望行为与实际行为；
- 可选的本地诊断包（可能包含目录路径，请先检查敏感信息）。

## 文档

- [使用说明](docs/02-使用说明.md)
- [技术栈说明](docs/01-技术栈说明.md)
- [变更记录](CHANGELOG.md)
- [路线图](ROADMAP.md)
- [代码链路图谱](ARCHITECTURE.md)
- [历史验证记录](docs/verification.md)

## 许可证

当前仓库尚未添加 `LICENSE` 文件；在补充许可证前，保留所有权利。如果你希望以特定开源许可证使用或分发本项目，请先通过 Issue 联系维护者。

---

如果这个项目对你有帮助，欢迎点一个 ⭐ Star 支持后续开发。

ExplorerTabs 是独立项目，与 Microsoft 无关联。Windows 与 Windows Explorer 是 Microsoft Corporation 的商标或产品名称。
