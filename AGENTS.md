# AGENTS.md · Desk Todo

> 独立仓库 `HS-Desk-To-Do`（展示名 Desk Todo）的工作约定。动任何东西之前先读完本文件。
> **改动明细**记在同目录 [`CHANGELOG.md`](CHANGELOG.md)——本文件只留提纲，不写细节。

---

## 一、这是什么 / 给谁用

- **产品**：Desk Todo —— Windows 10/11 x64 的**桌面悬浮待办**。默认只显示一条紧凑待办行；背景、内容和文字透明度可分别设置。
- **面向谁**：作者自己在桌面上用。**本地优先：无需账号、无需联网。**
- **它解决什么**：待办工具要么太重（要开一整个窗口），要么太轻（放不下重复、子任务、提醒）。这个悬浮在桌面上，随时能记、随时能打勾，同时有完整的日历、重复、提醒、备份能力。
- **形态**：**WPF，`net10.0-windows`**。另有单文件便携版。
- **源码版本**：**2.26.0**（`DeskTodoWidget.csproj` + `README.md` 双处维护）。数据格式仍为 5。

### 两个发行形态，数据位置不同

| 形态 | 数据位置 |
|---|---|
| **原生版**（安装目录） | `%LOCALAPPDATA%/DeskTodoWidget/desk-todo-native.json` |
| **便携版** | EXE 旁的 `Data/desk-todo-native.json` |

- 原生包**自带运行时**，**请保留整个 native 目录**。
- 每次发布的 EXE 文件名**自动附带项目版本号**；启动器识别版本化文件名，也兼容旧版入口。
- 便携版**不会自动读取**其他设备或本机安装版的数据。
- ⚠️ **分享时只分享程序和说明，不要包含自己的 `Data`。**

---

## 二、风格基调

**紧凑、明确焦点、不喧宾夺主。**

- **默认只显示一行。** 详情按需展开（点 ↗ 开 480px 宽详情窗口），不要把信息全堆在悬浮窗上。
- **透明度分三通道**：背景、内容、文字**分别控制**，100% 表示不透明。
- **按钮悬停是颜色反馈**，不连文字一起变淡。
- **确认弹窗、编辑窗口、管理窗口用不透明实色背景**；菜单、输入框、通用按钮统一为实色表面。**桌面悬浮背景保留原主题渐变。**
- **14 种浅色主题**，独立菜单 / 任务字体，完整色值框与颜色选择器。
- **中文界面。**
- **不要做**：小窗里塞多层导航；用透明度变化来表达状态（用户看不出来是状态还是设置）。

---

## 三、使用说明

双击 `启动桌面待办助手.cmd` 启动已发布的最高版本。2.25.0 源码构建后的入口是 `release/native/DeskTodoWidget-2.25.0.exe`。
便携版构建到 `release/portable/DeskTodoWidget-2.25.0.exe`；已安装 .NET 10 Desktop Runtime 时可构建 `release/native-lite/DeskTodoWidget-2.25.0.exe`。

### 日常操作速查

- **`Ctrl+Alt+N` 全局快速记录**，支持「明天 14:30 评审设计」这类输入。
  ⚠️ 日期写在标题开头：「今天 / 明天 / 后天 / 周几 / 下周几 / 3月5日」，后面可加「14:30」或「下午3点」。快捷键被占用会提示，仍可用 `＋` 按钮。
- **点 ↗** 打开详情窗口（日期、备注、子任务、重复规则、历史）。
- **只写标题进个人待整理**。在「我的今天」安排工作；日视图的工作时段与实际截止日、提醒及重复锚点分别保存。`Ctrl+K` 跨个人和作业对象查找。
- **删除进回收站**，支持恢复和**会话内撤销**；永久删除单独确认。便签、快捷入口删除后可撤销一次。
- **重复**：每天 / 工作日 / 每周 / 每两周 / 每月 / 每年。完成后生成下一次；**重复勾选同一次不会生成多个副本**；重新打开本次**不会自动删除**已生成的下一次。
- **关闭窗口收起到托盘**，退出请用托盘「退出」。
  ⚠️ **提醒要求程序在运行**；电脑休眠 / 关机期间不能发出提醒，恢复运行后会处理过期提醒。到点写入 **Windows 通知中心**（完成 / 1 小时后 / 明天早上），并仍打开应用内提醒窗口；通知未能显示时退回托盘气泡。
- 文字 / 内容极低透明度会受桌面壁纸影响；看不清时用「**重置字体与透明度**」（**不会删除待办或草稿**）。

### 数据与恢复

- 每次覆盖保存前保留 `desk-todo-native.json.previous.json`；日期快照在同目录 `backups`。
- 本地数据**保留上一版和最近 14 个日期的自动快照**。
- 恢复前**另外保存当前工作区**；**损坏 / 超大 / 未来版本的备份会被拒绝**。
- 完整 JSON 备份**不包含外部声音或动画文件**；换电脑时需一并复制自定义提醒媒体。

**换新版软件时的迁移路径：**

1. 旧版：「设置 → 事项与数据 → 导出完整数据」（更早版本用管理窗口或托盘「备份 / 恢复 → 导出完整备份」）。
2. 新版 EXE：「设置 → 事项与数据 → 导入完整数据」。
3. 核对数量并确认。**导入会替换当前工作区**，导入前数据另存为 `before-restore-*.json`，**不会合并出重复事项**。

⚠️ **CSV / ICS 是给表格或日历应用的导出格式，不用于完整工作区恢复。**

---

## 四、架构地图

```text
11_desk_todo/
├── DeskTodoWidget.csproj      # ← 版本号在这里（与 README 双处维护）
├── App.xaml / App.xaml.cs  GlobalUsings.cs
├── Models/  Views/  Properties/
├── JobKernel/                 # 作业单、只追加事件、进件解析、例外带、台账与改期试算（net10.0，无 WPF）
├── JobKernel.Tests/           # 不启动界面的内核检查
├── Services/
│   ├── AppDataStore.cs              # 数据读写与快照
│   ├── WorkspaceRuntime.cs          # 工作区状态
│   ├── RegressionValidation.cs      # --self-test 回归入口
│   ├── JobRegression.cs  JobIntakeRuntime.cs
│   ├── WorkspaceRegression.cs  MaintenanceRegression.cs  AuditRegression.cs
│   ├── CalendarRuntime.cs  CalendarLayout.cs
│   ├── ReminderSchedule.cs  ReminderPlayback.cs  ActionableReminders.cs
│   ├── TaskQueryService.cs  TaskExport.cs
│   ├── WidgetThemeCatalog.cs  TypographySettings.cs  ThemedWindows.cs
│   ├── DesktopLayout.cs  BorderResize.cs  ShortcutIcons.cs  ShortcutTarget.cs
│   ├── QuickCaptureHotkey.cs  QuickCaptureParser.cs
│   ├── DataToolsRuntime.cs  UsabilityRuntime.cs
│   ├── AppIconFactory.cs  CrashLog.cs  ReleasePublishing.ps1
├── DeskTodoPortable.py        # 便携版打包
├── build-native.ps1  build-portable.ps1
├── TestData/  docs/
├── release*/  release-spec/   # 发布产物与规格（多数在 .gitignore 中）
└── 启动桌面待办助手.cmd
```

---

## 五、硬性规定

### ⚠️ 最关键的一条：月度重复的日期锚定

1. **月度重复靠 `TodoTask.RepeatAnchorDay` 锚定**（`0` = 未锚定；**首次完成时按截止日锚定**）。
2. **月度推进绝对禁止用 `AddMonths` 从上一期推算。**
   短月（二月）收敛后的日期会基于**已收敛的上一期**继续推，导致**漂移不可逆**（1/31 → 2/28 → 3/28 → …）。
3. **正确行为**：短月取当月最后一天，后续月份**自动回到原始锚定日**（1/31 → 2/28 → **3/31**）。
4. **原始日随每一期传递。** 编辑截止日期或重新选择"每月"规则时，**按新的可见日期重新锚定**。
5. **旧数据无需迁移**；未锚定的事项在首次完成时按当前截止日期锚定。

**这条是本项目历史上最严重的 bug 类别，改任何与重复、日期推进、完成操作相关的代码前先读这一节。**

### 其他硬性规定

1. **数据格式版本 5。** 作业单、事件和进件在根上；任务、便签、快捷入口、提醒设置和草稿在 `personal`。从格式 4 迁入时这些个人数据原样保留，**不会升成作业单**。格式 4 仍用**原更新时间**给旧完成事项补足完成时间。历史记录**最多保留最近 2000 条**。比 5 新的文件拒绝打开。`RepeatAnchorDay` 和每月推进算法不在这次迁移里改。
2. **发布包流程**：**先复制并校验，再替换旧目录**；短暂文件占用**自动重试**，失败时**保留旧版**。
3. **便携版 `Data` 随升级保留**，**不进入可分享的构建暂存包**。
4. **发布包要记录**源码文件哈希、版本、基础提交、回归结果和发布文件哈希；替换前保留旧包。
5. **构建旧 Python 版不再清空全部历史发布。**
6. **部分损坏事项恢复前必须成功备份原始数据**；备份失败时**停止恢复**，避免后续自动保存覆盖原始内容。
7. **普通事项变化不重建快捷栏**（保留图标控件与滚动位置）；编辑图标 / 目标 / 名称 / 常用顺序时才更新。
8. **单纯翻页、点选日历日期不触发全工作区写盘和备份**；切换模式及未保存草稿仍正常保存。
9. **极限日期下完成重复事项导致日期溢出**时：当前完成操作仍保存，**无法生成下次时记录原因**；ICS 在最大日期**省略 `DTEND`**，用标准一天默认时长，避免导出零时长事件。
10. **全局快捷键和实例激活在 `--allow-multiple` 模式下不注册。**
11. **文本文件一律 LF**，见根 `AGENTS.md` 第三节第 1 条。

---

## 六、改完必须自查

```powershell
dotnet build .\DeskTodoWidget.csproj -c Release
dotnet .\bin\Release\net10.0-windows\DeskTodoWidget.dll --self-test --test-report .validation_output\regression.json
.\build-native.ps1 -SourceRevision <基础提交> -SourceDirty
.\build-native.ps1 -Portable -SourceRevision <基础提交> -SourceDirty
```

不编译界面时，先跑作业内核：

```text
dotnet run --project JobKernel.Tests/DeskTodo.JobKernel.Tests.csproj --no-launch-profile
```

**完整 `--self-test` 需要 .NET 10 SDK 和交互式 Windows 桌面。** Linux 上可以 `dotnet build -p:EnableWindowsTargeting=true` 编译 C# 与 XAML，这不是可运行的桌面包，也不能代替 `--self-test`。回归检查使用**自动创建和清理的独立测试目录**，不读写个人待办。

看 V3 演示数据：

```powershell
dotnet run --project .\DeskTodoWidget.csproj -- --allow-multiple --data-path .\TestData\v3-demo\desk-todo-native.json
```

已发布的 `DeskTodoWidget-2.21.0.exe` 会拒绝格式 5。要先在 Windows 上重新构建这份源码。

覆盖范围：任务编辑、保存失败恢复、筛选 / 进度、草稿、透明度、图标、提醒，以及回收站、子任务、重复生成、历史、备份、延后和快捷入口校验。

### ⚠️ 本机跑 dotnet 前必须补齐环境变量

沙箱 / agent shell 启动时会缺若干 Windows 环境变量，导致 `dotnet restore` / `build` / `nuget list source` 统一报
`error : Value cannot be null. (Parameter 'path1')`（根因在 `NuGetEnvironment.CalculateFolderPath`）。**与项目无关，任何 .NET 项目都会中招。** 先补：

```bash
export APPDATA='C:/Users/harold/AppData/Roaming' LOCALAPPDATA='C:/Users/harold/AppData/Local' \
  ProgramData='C:/ProgramData' ALLUSERSPROFILE='C:/ProgramData' ProgramFiles='C:/Program Files' \
  windir='C:/Windows' SystemRoot='C:/Windows' SystemDrive='C:' ComSpec='C:/Windows/System32/cmd.exe'
```

⚠️ **Git Bash 会吞掉参数里的反斜杠**——路径型参数（如 `--test-report .validation_output\x.json`）**必须写成正斜杠**，否则会静默生成到错误文件名。

### 修 bug 的固定流程（按顺序做，不要跳）

1. **bump 版本号**：`DeskTodoWidget.csproj` **和** `README.md` 两处。
2. **`README.md` 加一段「X.X.X 检查与修复」**，写清修了什么、为什么。
3. **补回归断言**（`Services/RegressionValidation.cs` 及相关回归类）。
4. **跑 `--self-test` 全绿。**

### 额外确认

- **改了重复 / 日期** → 加断言覆盖：短月后恢复原日、链式完成两期后日期仍正确、**既有「闰月 1/31→2/29」契约保持不变**。
- **改了保存 / 备份** → 确认备份失败会停止恢复，而不是继续写。
- **改了发布脚本** → 确认便携版 `Data` 不进暂存包。

---

## 七、不确定就问，不要猜

以下情况**必须停下来问**：

- 要改**数据格式版本**（当前 5）或写新的迁移。
- 要改 `RepeatAnchorDay` 的语义、锚定时机，或重复推进算法。
- 要改**发布包结构**、`release-spec/桌面待办助手.spec`，或替换旧目录的策略。
- 要改 `release/` / `release-previous/` / `release-native-staging/` 下的内容（**多数在 `.gitignore` 中**）。
- 要**删除**用户数据文件、快照或 `backups`。
- 要改回收站 / 撤销的语义，或改成"永久删除不单独确认"。
- 要引入任何联网能力（本产品定位明确是不联网）。

---

## 八、修改历史大纲

> 细节见 [`CHANGELOG.md`](CHANGELOG.md)。

| 日期 | 版本 | 一句话 |
|---|---|---|
| 2026-12-10 | 2.26.0 | 轻量专注计时与单任务耗时、Ctrl+K 命令面板前缀路由与相关度排序、partial 模块解耦与待办行渲染缓存 |
| 2026-12-09 | 2.25.0 | 快记待整理与字段预览、我的今天和时段排程、下一步子任务、工作区查找、作业自动切换与进件原地修正 |
| 2026-12-08 | 2.24.0 | 独立仓整理、工作模式切换、可配置全局快捷键、快记 `#项目`/`!优先级`、多步撤销栈、后台落盘与外观脏检查、单文件压缩与 `zh-Hans` 体积瘦身 |
| 2026-11-18 | 2.23.0 | 补齐交付核对缺件投影核销、剪贴板/TSV进件与补全确认、在窗单抽屉、作业详情与改期试算、管理台作业页签、台账导出、V3 损坏恢复备份及构建清单哈希 |
| 2026-11-12 | 2.22.0 V3 预览 | 进件槽和例外带；内核是作业单加只追加事件，旧待办留在个人侧槽 |
| 2026-11-11 | 源码未替换启动程序 | 追加事项 CSV 和仪式模板；仪表盘仍启动 DeskTodoWidget-2.21.0.exe |
| 2026-11-06 | 2.21.1 源码未发布 | 导入友好拒绝与深色主题可读色，隔离回归 |
| 2026-09-21 | 未发布 | 数据格式与离线边界保持不变，未做语言经理重复模板 |
| 2026-09-01 | 2.9.0 / 2.9.1 | 发布前源码快照（`release-previous/`） |
| 2026-09-10 | 2.15.0 | 发布前源码快照 |
| — | 2.20.4 | 旧备份子任务重开、导入空字段崩溃、部分损坏恢复前强制备份、极限日期溢出、快捷栏不重建、翻页不写盘、发布包先校验后替换 |
| — | 2.21.0 | 通知中心提醒、快记日期、每两周/每年、悬浮窗搜索与今日已完成、日历拖动改期、深色主题 |
| — | 2.20.5 | **月度重复日期漂移修复**（`RepeatAnchorDay` 锚定）；重复生成清除回收站标记 |
| — | 本轮更新 | 日历按钮直切模式、快捷图标箭头按需显示、设置右栏并排、日历六种范围、导出范围选择、全量数据导入导出、透明度三通道统一、实色弹窗与悬停反馈、详情窗口、九点抓手、管理窗口 960×650、每显示器 DPI |

---

## 九、相关文件

- [`README.md`](README.md) — 面向用户的完整说明（**版本号需与 csproj 同步维护**）
- [`docs/optimization-review.md`](docs/optimization-review.md) — 2.20.4 → 2.20.5 优化评审与修复记录（含「已核对并否定的假设」）
- [`release-spec/桌面待办助手.spec`](release-spec/桌面待办助手.spec) — 发布规格
- [`build-native.ps1`](build-native.ps1) / [`build-portable.ps1`](build-portable.ps1) — 构建脚本
- [`TestData/`](TestData/) — 视觉与布局测试数据
