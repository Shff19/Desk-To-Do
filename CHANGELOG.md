# 桌面待办助手 · 修改历史

## 2026-12-12 · 2.26.1 · 保存可靠性、提醒与专注计时修复、查找和作业台提速

- **保存与恢复**（`Services/PersistenceRuntime.cs`、`Services/AppRuntime.cs`、`Services/DataToolsRuntime.cs`）：后台串行写入只保留一份待写快照，异步通知界面，按写入序号丢弃旧结果；同步保存不再与界面反馈互等。导入成功只刷新界面，避免再次轮换前一版备份。实例激活改用事件等待，独立运行时跳过注册和开机启动同步。
- **便签与退出**（`Views/StickyNoteWindow.xaml.cs`、`Views/FloatingWidgetUsability.cs`）：区分未提交的本地输入和模型回填，复用外观资源。收集草稿、窗口位置、便签内容和布局后统一保存。主动退出与资源释放共用一次最终写入。
- **专注计时**（`Services/FocusSessionRuntime.cs`）：每段以倒计时剩余秒数为上限，保存时保留不足一秒的余量。退出写入失败时继续当前专注并回退临时历史，重试成功仅记录一次。
- **提醒**（`Services/ActionableReminders.cs`、`Views/ReminderCenterWindow.cs`、`Views/FloatingWidgetVisuals.cs`）：区分提前提醒与截止提醒；已打开的提醒列表按待处理任务更新，全部处理后关闭。改善深色高亮对比度，分离文字和内容透明度，按系统实际主题刷新。
- **查找与界面**（`Services/WorkspaceSearch.cs`、`Services/TaskQueryService.cs`、`Views/FloatingWidgetTaskRow.cs`、`Views/MainWindow.xaml.cs`）：命令面板拆词一次，按原始标题和相关度排序；两处待办查找均覆盖子任务。提示栏独立刷新，待办按对象及显示字段复用控件，已完成标题用删除线表示。管理台延迟刷新隐藏页签。
- **作业计算与显示**（`JobKernel/ExceptionStrip.cs`、`JobKernel/JobLedger.cs`、`Views/MainWindowJobs.cs`、`Views/FloatingWidgetJobs.cs`）：共享事件索引和例外计算结果，保留冲突优先级及同组首个碰撞对象；筛选时复用台账卡片，悬浮窗跳过隐藏的作业区域。
- **构建溯源**（`build-native.ps1`）：源码哈希列表排除子项目的 `bin/`、`obj/` 编译输出与还原缓存，避免同一份源码的记录受本机构建路径和历史产物影响。
- **验证**：作业内核检查及 Windows `--self-test` 50 项通过，包含文件占用、失败重试、便签编辑保护、延迟计时、提醒与控件复用。见[测试方法和前后对比](docs/optimization-review-2.26.1.md)。

## 2026-12-10 · 2.26.0 · 轻量专注计时、Ctrl+K 命令面板升级与模块解耦

- **轻量专注计时与耗时记录（`Models/TodoTask.cs`、`Services/FocusSessionRuntime.cs`、`Views/FloatingWidgetFocus.cs`、`Views/FloatingWidgetWindow.xaml`、`Views/TaskDetailsWindow.cs`）**：
  - 新增可选持久化字段 `trackedSeconds`（`WhenWritingDefault`，Schema 保持 5；`CopyFrom` 取较大值防止编辑弹窗覆盖运行中耗时；重复生成的下一期清零）；
  - 单会话 UTC 墙钟锚定计时，支持 `15 / 25 / 45 分钟` 倒计时与正计时，仅在运行期间启用 1 秒 UI 定时器；空闲时隐藏专注条，托盘提示在计时期间实时展示倒计时并截断至 63 字符内；
  - 暂停、切换、完成、软删除、退出均只增量 flush 一次不重复计数；导入备份清空运行态计时；倒计时超时按目标时长封顶；单次满 60 秒写入「专注记录 / 完成专注」历史。
- **Ctrl+K 命令面板升级（`Services/WorkspaceSearch.cs`、`Views/WorkspaceSearchWindow.xaml`、`Views/WorkspaceSearchWindow.xaml.cs`）**：
  - 新增 `PaletteMatcher` 多词 AND 与相关度排序（精确 > 前缀 > 边界 > 子串 > ASCII 有序子序列），以及 `PaletteQuery` 前缀路由（`>` / `＞` 命令与主题模式，`+` / `＋` 与无命中快记创建回退）；
  - 补齐视图、新建、置顶/锁定、工作模式、撤销栈、专注控制与主题切换命令；未完成待办行支持 `Shift+Enter` 完成与 `Alt+Enter` 开启 25 分钟专注，方向键支持首尾循环。
- **模块解耦与渲染缓存（`Services/PersistenceRuntime.cs`、`Services/TrayIntegrationRuntime.cs`、`Views/FloatingWidgetVisuals.cs`、`Views/FloatingWidgetTaskRow.cs`、`Views/FloatingWidgetWindow.xaml.cs`）**：
  - 拆出持久化、托盘集成、视觉外观与待办行构建 `partial` 文件；
  - `RefreshTasks()` 增加 `BuildTaskListSignature` 渲染缓存，无关 `Announce` 及每秒专注 tick 复用现有行控件，不重建视觉树。
- **回归覆盖（`Services/FocusAndPaletteRegression.cs`、`Services/RegressionValidation.cs`、`App.xaml.cs`）**：新增 `focus-session` 与 `command-palette` 套件，覆盖时长格式、暂停/恢复/切换/防双计、超时封顶、重复任务清零、退出落盘、软删除、UI 专注条与行控件复用、前缀路由与排序。

## 2026-12-09 · 2.25.0 · 快记、每日计划与作业查找

- 快记以无截止日的个人待整理为起点；逐项预览或取消字段识别，保留标题原文，可主动附上文件路径或网页。从外部窗口唤起后可返回原窗口。草稿保留来源及字段选择。
- 个人待办可安排今天或明天、手工排序、标记已整理。昨日未完成、已开始及临近截止的待办进入候选；真实截止独立提示。悬浮行展示并勾选下一步，仍可完成整个待办。
- 日历日视图支持半小时时间格及 30/60 分钟工作时段，支持拖动、跨日、冲突检查及移除；在窗作业独立展示。日视图安排工作，周/月日期格仍用于修改截止日。重复生成的新一期不继承本期安排。
- 自动模式仅按待处理进件、在窗或异常作业展开。两处进件入口都能查看摘录、修正并重新解析，再人工确认；保留原进件身份、来源和接收时间。
- `Ctrl+K` 分组查待办、子任务、作业、便签、快捷入口，并可跳转到具体子任务。「我的今天」「个人待整理」和日历排程也可用键盘直达。
- 数据格式仍为 5；缺省的个人计划字段不会改变旧任务。回归入口增加快记原文及草稿、收件箱、跨日安排、截止与重复隔离、半小时时段、工作区查找与进件重试检查。

## 2026-12-08 · 2.24.0 · 独立仓整理、体验升级、性能微调与包体积瘦身

- **独立仓清理与旧版归档**：将历史 Python/Tk 源码（`DeskTodoPortable.py`、`build-portable.ps1`、`release-spec/`）归档至 `legacy/`，清理 `README.md` / `AGENTS.md` 中的父仓库悬空相对路径。
- **体验升级（`Models/AppState.cs`、`Services/QuickCaptureHotkey.cs`、`Services/QuickCaptureParser.cs`、`Services/WorkspaceRuntime.cs`、`Views/FloatingWidget*.cs`）**：
  - 设置新增「悬浮窗工作模式」（自动 / 仅个人待办 / 作业台优先），纯待办用户可隐藏作业进件槽；
  - 设置支持切换全局快记快捷键（`Ctrl+Alt+N` / `Ctrl+Shift+N` / `Alt+Shift+N` / `Ctrl+Alt+T` / 禁用）并即时重注册；
  - 快记新增尾缀 `#项目名` 与 `!紧急`/`!高`/`!低` 优先级标签解析；
  - 撤销升级为最多 10 步的会话内撤销栈；悬浮窗列表支持按需「继续显示」展开超过 12 项。
- **性能与细节加固（`Services/AppDataStore.cs`、`Services/AppRuntime.cs`、`Models/AppState.cs`、`Views/FloatingWidgetWindow.xaml.cs`）**：窗口拖动位置改走串行后台落盘队列（显式保存/退出时同步等待完成）；每日快照清理仅在新建当日备份时扫描目录；`AppState.Normalize()` 改用 `HashSet` 消除嵌套扫描；`SaveAndRefresh` / `ApplyVisualSettings` 增加外观脏检查并缓存冻结 `ReminderTextBrush`；托盘 `NotifyIcon.Text` 增加 63 字符安全截断。
- **发布包体积优化（`DeskTodoWidget.csproj`、`build-native.ps1`）**：限定卫星语言资源为 `zh-Hans`，原生与便携构建统一启用单文件压缩与非调试裁剪开关并剔除 `createdump.exe`（`release/native` 由 204.1 MB / 476 文件降至 72.6 MB / 2 文件，`release/portable` 由 81.6 MB 降至 72.6 MB）；新增 `-FrameworkDependent` 开关支持约 24.0 MB 轻量发布（`release/native-lite`）。

## 2026-11-27 · 2.23.1 · 代码审计修复（损坏格式保护、备份精确匹配、多行 CSV 与作业窗口一致性）

- **损坏字段类型拒绝对照（`JobKernel/JobSchema.cs`、`Services/AppDataStore.cs`）**：对非数组的 `jobs`/`events`/`intake` 或非对象的 `personal` 显式抛出 `JsonException` 触发 `.unreadable` 备份；备份轮换仅清理 `yyyyMMdd` 合法日期快照，不再误删手工文件。
- **撤销栈、多行 CSV 往返与进件计数修复（`Services/WorkspaceRuntime.cs`、`Services/UsabilityRuntime.cs`、`Services/TaskExport.cs`、`Services/ItemImport.cs`、`JobKernel/JobTicketParser.cs`）**：完成与删除撤销互清避免误撤销；状态机 CSV 解析保留引号内换行；文件夹/ZIP 先统计真实总文件数再截取 40 项预览。
- **单边窗口起日与在窗摘要统一（`JobKernel/JobText.cs`、`Views/IntakeConfirmWindow.cs`、`JobKernel/ExceptionStrip.cs`、`Views/FloatingWidgetJobs.cs`）**：单边 `WindowStart` 导出 `开始:` 且弹窗校验起止顺序；`ActiveCleanJobs` 仅计当日在窗单，有未确认到期进件时展示异常条。

## 2026-11-25 · 2.23.1 · 全仓审计修复（启动器选最高版本、窗口起止解析、大 ZIP/递归核对与安全/持久化加固）

- **启动器语义版本选择（`启动桌面待办助手.cmd`）**：按语义版本号倒序选取最新 `DeskTodoWidget-*.exe`，不再按字典序误启旧版发行包。
- **作业进件与交付核对修复（`JobKernel/JobTicketParser.cs`、`JobKernel/JobText.cs`、`JobKernel/JobWorkflow.cs`、`Views/FloatingWidgetJobs.cs`）**：CSV/TSV 的「窗口 / window」列改走 `ApplyWindow` 同时识别起止日（不再把起始日误当截止日）；`.zip` 交付包放宽至 512 MB 上限；`ListNames` 递归扫描子目录且解除 80 文件截断并捕获损坏 ZIP `InvalidDataException`；`BuildChecklist` 传入 `events` 自动扣减往轮已核销缺件。
- **快捷方式安全、提醒与主题同步（`Services/AppRuntime.cs`、`Services/ReminderPlayback.cs`、`Services/QuickCaptureParser.cs`）**：`LaunchShortcut` 收紧协议白名单（仅允许 `http`/`https`、受信任应用协议与本机路径）；系统浅深色切换同步刷新应用资源与托盘图标；守卫 `MediaFailed` 空 `ErrorException`；快记解析拒绝裸数字+空格误拆为提醒并修正「晚上12点」跨日滚动。
- **便携隔离、CSV 回导与持久化稳健性（`Services/CrashLog.cs`、`Services/ItemImport.cs`、`Models/TodoTask.cs`、`Services/AppRuntime.cs`）**：`PORTABLE` 崩溃日志隔离至 `Data\crash-logs`；`ItemImport.Parse` 按表头动态映射列兼容 `TaskExport.Csv` 8 列导出；`TodoTask` 通过 `IJsonOnDeserializing`/`IJsonOnDeserialized` 解除 `ReminderAt` 与 `ReminderSent` 反序列化键顺序耦合；`SetWidgetVisibility` 无状态变化时跳过启动写盘与备份轮转。

## 2026-11-19 · 2.23.1 · 作业详情窗刷新摘挂控件（源码，未替换启动程序）

### 改了什么

- 程序集版本升为 **2.23.1**；`JobDetailsWindow.Refresh()` 在重建改期试算区前对 `DatePicker`、预览与弃权输入框调用 `ReleaseFromParent`，避免 `_body.Children.Clear()` 后控件仍挂在已移出树的 `StackPanel` 下。

### 为什么

详情窗打开期间若改期试算写入事件并刷新状态，第二次 `Refresh()` 会把仍属旧面板的日期选择器再次 `Add` 进新面板，触发 WPF `InvalidOperationException`，CI `verify (false)` 的 `--self-test` 在 `JobRegression.CheckWidget` 失败。

### 怎么验证的

既有 `JobRegression` 在详情窗打开时调用 `ProbeJobReschedule` 的路径覆盖；Windows `--self-test` 需在本地或 CI 执行。

## 2026-11-18 · 2.23.0 · V3 全生命周期闭环与恢复防线（源码，未替换启动程序）

### 改了什么

- 程序集与文档版本升为 **2.23.0**；数据格式保持 **5**，事件与进件枚举值不变，可与 2.22.0 双向读写。`RepeatAnchorDay` 与每月/每年推进算法未改动。
- `JobPhase.EffectiveMissingFiles` / `EffectiveReceivedFiles` 从只追加的 `DeliveryChecked` 事件投影已核销缺件；催稿草稿仅列仍缺文件，全部补齐后自动退出缺件冲突态并推进到后续动作。
- 新增纯内核 `JobLedger`：统一投影作业阶段（需处理、在窗无冲突、待进窗、证据落地、弃权落地）、提供不写盘的改期窗口碰撞预览，以及带表格公式注入防护的作业台账 CSV 和 Markdown 简报导出。
- 进件槽与解析器升级：支持剪贴板一键粘贴（`JobWorkflow.IngestText`）、TSV 与分号 CSV、拆分「源语言 / 目标语言」自动合成语对、`2026年11月25日` 中文日期、`---` 多单分隔，以及待确认草稿的「补全确认…」弹窗（`IntakeConfirmWindow`）。失败文本仍进入待识别，绝不写入 `TodoTask`。
- 悬浮窗与管理工作台闭环：悬浮窗保留早间平静默认态，新增可折叠「在窗正常 · N 单」面板、台账导出与「详情 ↗」（`JobDetailsWindow`，含全部六类只追加动作、改期碰撞试算器与完整事件流）；`MainWindow` 新增第四页签「作业单」（`MainWindowJobs`），原个人待办、便签与历史页签（索引 0–2）保持原样。
- 存储、多实例与构建脚本修复：`AppDataStore.RepairInPlace` 将 `Jobs / Events / Intake` 空项纳入恢复前强制备份保护；`ReadBackup` 支持不含旧 `tasks` 键的纯 Schema 5 作业备份；导出/导入确认框展示作业单与事件数量；`AppRuntime.Dispose` 按属主还原 `ThemedWindows.Settings`；`build-native.ps1` 构建清单纳入 `JobKernel`、`JobKernel.Tests` 与 `docs` 源码哈希。

### 为什么

2.22.0 首版预览建立了进件槽和例外带，但存在三处闭环断层：一是缺件补齐后执行交付核对仍无法解除 `MissingFiles` 标记，作业单被永久困在催稿动作；二是在窗正常单和已落地单在悬浮窗与管理台均不可见，按期完成的单无法提前挂接交付证据，落地后也无法回查事件流或导出台账；三是 Schema 5 新增集合漏入了部分损坏恢复前的原文件备份门禁，`build-native.ps1` 也漏计了 `JobKernel` 目录哈希。

### 影响谁

使用 V3 作业进件、例外带、改期排期试算与完整数据备份的用户。旧格式 4 与 2.22.0 格式 5 数据无需迁移即可直接打开；仪表盘已发布的 `DeskTodoWidget-2.21.0.exe` 仍未替换，需在 Windows 本机用 `build-native.ps1` 重建。

### 怎么验证的

扩充 `JobKernelChecks`、`JobRegression` 与 `MaintenanceRegression`（覆盖缺件事件核销、TSV/双语列/中文日期粘贴、草稿补全确认、改期碰撞预览与记录、台账公式防注入、Schema 5 局部损坏备份、纯 V3 备份导入、多实例主题隔离、悬浮窗在窗单展开及主窗口作业单页签），并在云端沙盒完成全量 UTF-8 LF、XML/XAML 绑定、C# 符号与内核差分验证；Windows 交互式 `--self-test` 与单文件发布包需在本地 Windows `.NET 10 SDK` 环境执行。

## 2026-11-12 · HS 名称与岗位文案

- 仪式模板及数据工具提示引用 HS Dashboard；源码构建及隔离自测通过，现有 2.21.0 发行包未替换。

## 2026-11-12 · 2.22.0 · V3 预览（源码，未替换启动程序）

### 改了什么

- 程序集版本改为 **2.22.0**。这是第一版可见的 V3 预览，不是 2.21 的补丁。数据格式升到 **5**。
- 新的主对象是 `Job` 和只追加的 `JobEvent`。阶段只从事件投影：`EvidenceAttached` 或 `WaiverRecorded` 才算落地。动作不能改写旧事件。
- 悬浮窗增加进件槽和例外带。进件解析成功只产生待确认票据；失败进入待识别。两条路径都不调用事项 CSV 导入，也不把标题写成 `TodoTask`。
- 已有作业单且不在日历模式时，早上默认收起待办墙，只留例外带。无冲突时显示「今日 N 单在窗，无冲突。」个人待办、重复、提醒、便签从「个人侧槽」打开。
- 动作包：复制催稿草稿、对照文件夹写交付核对、从目录写作业条、计算窗口相撞。催稿和核对只追加事件。证据或书面弃权才落地。
- 格式 4 的任务、便签、快捷入口、提醒、草稿和历史迁入 `personal`。`repeatAnchorDay` 原样保留，每月重复算法没有改。
- 演示数据在 `TestData/v3-demo/`。`--self-test` 增加 `JobRegression`：内核断言、格式 4 迁移、演示文件加载，以及 Windows 上的悬浮窗交互。

### 为什么

作业单如果继续做成标题待办，进件失败和冲突都会混进个人列表。V3 预览先把进件槽和例外带放进现有悬浮窗，内核从第一天就是作业单加事件。

### 影响谁

打开这份源码的人。已发布的 `DeskTodoWidget-2.21.0.exe` 和仪表盘入口不会读到这些改动，也会拒绝格式 5。需要在 Windows 上重新构建后，用 `--allow-multiple --data-path TestData/v3-demo/desk-todo-native.json` 查看。个人待办数据会在第一次用新版本打开时迁入侧槽，不会变成作业单。

### 怎么验证的

Linux 上跑通 `JobKernel.Tests`（迁移、解析成功/失败、失败不产生待办、例外带、动作只追加事件、演示文件摘要）。同一环境用 `EnableWindowsTargeting=true` 编译了 WPF 工程的 C# 和 XAML。`--self-test` 需要交互式 Windows 桌面，这里没有跑。

## 2026-11-11 · 追加 CSV 和仪式模板（源码，未替换启动程序）

- 数据工具里可以追加事项 CSV：先看行数，坏行跳过，追加后保留原有事项，来源文件名写进备注。这和会替换全部数据的 JSON 导入分开。
- 仪式模板有四条：周一复核 SLA、周三术语庭、周五校准卡、交付当天早上只打开一个生产工具。默认不写入。确认后才追加。日期不会从 FI-LM 自动出现。
- 仪表盘仍启动 `DeskTodoWidget-2.21.0.exe`。这个环境不能重新生成该程序。

## 2.21.1 · 2026-11-06 检查与修复（源码未发布）

- 导入控制路径捕获 `InvalidDataException`；损坏、超大和未来版本备份友好拒绝，不触发确认、恢复或额外保存。UI 与隔离回归共用内部执行入口；正常导入及取消语义不变。
- 主题资源入口及 `TypographySettings.Apply` 使用现有可读色解析，防止便签刷新或字体应用把深色文字重新覆盖回深色表面；不改写保存的颜色偏好。
- 字体/提醒设置窗口普通文案跟随 `TextBrush`，警告使用深浅主题各自的 `WarningTextBrush`；用户选色预览保持原色。
- 新增 `AuditRegression`，接入 `--self-test`：先复现导入异常及 night 主题对比度失败，修复后 Release 构建 0 警告/0 错误、完整自测通过；覆盖工作区字节保护、正常/取消导入、深浅反复切换、便签刷新、设置窗口及实际确认框。无发布包生成或替换。合成数据普通入口管理窗口已打开、控件可读取；PrintWindow 截图异常，未计为视觉验收通过，边界见根审计执行记录。

## 目录与展示名统一 · 2026-11-05

当前展示名：**Desk Todo**。外层目录由 `11_DeskTodoWidget` 更名为 `11_desk_todo`；实际应用目录为 `11_desk_todo`。内部入口 `release/native/DeskTodoWidget-2.21.0.exe`、端口、存储键和数据身份保持不变。[完整路径对照及兼容边界](../PATH-MIGRATION.md)。

- 同步现役路径引用与启动清单；历史记录不回写新名称，用户数据不迁移或改写。
- 本轮仅源码展示名调整，不替换 native/portable 发行包，程序集与 AppData 身份不变。


## 2026-11-05 · HS 品牌与字体统一

- 采用 2026-11-04 确认的纯红草书飞白 HS 标识，统一应用品牌展示与图标。
- 字体按 HS 工具字体系统 2.0 适配 UI / 双语阅读 / 等宽代码，保持已有布局密度与主题。
- 使用 `shared/brand/build.py` 构建独立素材，运行时不访问外部素材路径或其他工具进程。
- 窗口、托盘与 EXE 使用嵌入式 HS 图标；新默认字体含 Segoe UI 与中文回退，已有字体选择不改写。发行源校验新增 Assets；按已确认的本地更新流程重建 native/portable。


> 本文件是 [`AGENTS.md`](AGENTS.md) 的配套明细。`AGENTS.md` 里只留提纲，这里留细节。
>
> **写法**：每完成一次改动，先在下面「未发布」段起一条，写清**改了什么 / 为什么 / 影响谁 / 怎么验证的**；收尾时回填 `AGENTS.md` 第八节的提纲表。
> 同时要按固定流程 bump `DeskTodoWidget.csproj` + `README.md` 的版本号，并在 `README.md` 加一段「X.X.X 检查与修复」。
> 本文件从 2026-09-18 建立。2.20.4 / 2.20.5 的内容从 [`README.md`](README.md) 与 [`docs/optimization-review.md`](docs/optimization-review.md) 回填（README 里保留的是面向用户的版本）。

---

## 未发布

- 2026-09-21 当时未改数据格式（仍为 4），也未把 FI-LM 同步进来。重复性语言经理模板仍不做。
- 2026-11-18 起，当前未发布源码升至 2.23.0（数据格式仍为 5），补齐 V3 作业全生命周期闭环与恢复防线。见本文件开头。仪表盘仍启动 `DeskTodoWidget-2.21.0.exe`。

---

## 2.21.0 · 提醒、快记、重复与悬浮窗

### 改了什么

- **到点提醒写入 Windows 通知中心。** 通知上可完成、延后 1 小时、改到明天早上。应用内提醒窗口保留；通知失败时退回托盘气泡。
- **快速记录**认得周几、下周几、几月几日，以及上午 / 下午 / 晚上的钟点。非法日期或时间不改标题。
- **重复增加每两周、每年。** 每年记住原始月日；2 月 29 日遇平年落到 2 月 28 日，下个闰年回到 2 月 29 日。每月仍只用 `RepeatAnchorDay`，不从已收敛的上一期推算。
- **延后**增加 1 小时、明天早上和自选时间。
- **悬浮窗**可用 Ctrl+F 搜索、Ctrl+Z 撤销，今日底部收起当天完成的事项，并可按已有项目筛选。
- **周 / 月日历**可把待办拖到某一天以修改截止日期。同一天的提醒时间跟着移动。
- **夜色、炭黑、跟随系统。** 深色表面上文字偏暗时改用浅色字。便签保持浅色。

### 为什么

这些是每天在悬浮窗上会碰到、而微软待办和滴答清单已经有的操作。数据仍只在本机，没有账号或联网。

### 影响谁

使用提醒、重复和悬浮窗筛选的人。旧数据不用迁移；新的重复值和 `repeatAnchorMonth` 只在选择「每年」后写入。

### 怎么验证的

`dotnet build` 后跑 `--self-test`。回归覆盖快记、每两周、每年闰日、拖动改期和通知命令里的延后。

---

## 2.20.5 · 月度重复日期漂移修复

> 评审与修复记录：[`docs/optimization-review.md`](docs/optimization-review.md)（2.20.4 → 2.20.5）

### 改了什么

- **修复月度重复事项的日期漂移。** 每月 31/30/29 日的事项经过短月（如二月）后**不再永久变成 28/29 日**，后续月份**自动回到原始日期**（1/31 → 2/28 → **3/31**）。
- **原始日以 `repeatAnchorDay` 随事项保存并随每一期传递。** 编辑截止日期或重新选择「每月」规则时，按新的可见日期**重新锚定**。
- **旧数据无需迁移。** 未锚定的事项在**首次完成时按当前截止日期锚定**。
- 重复生成的下一期**始终清除回收站标记**（防御性修复，当前路径不可触达）。
- 新增回归：**月度锚定在短月后恢复原日**；**链式完成两期后日期仍正确**；**既有「闰月 1/31→2/29」契约保持不变**。

### 为什么（根因写清楚，避免重犯）

此前的实现**从上一期已收敛的日期继续推算**。一旦二月把 31 收敛到 28，三月就从 28 推 28——**漂移不可逆**。

**⚠️ 因此：月度推进绝对禁止用 `AddMonths` 从上一期推算。** 必须回到锚定的原始日，再按目标月的天数取 `min(锚定日, 当月最后一天)`。

### 影响谁

所有使用月度重复且截止日在 29/30/31 的用户。数据无需迁移——**但已发生的漂移不会自动回溯修复**（锚定值只在首次完成或重新编辑时写入）。

### 怎么验证的

`dotnet .\bin\Release\net10.0-windows\DeskTodoWidget.dll --self-test --test-report .validation_output\regression.json`，含上面三条新增回归。

### 已知未改动项

[`docs/optimization-review.md`](docs/optimization-review.md) 第 4 节「低优先级备忘」列出了**刻意未改动**的项；第 3 节「已核对并否定的假设」记的是"看起来是问题、实测不是"的项。**改这一块之前先读这两节。**

---

## 2.20.4 · 检查与修复

### 改了什么

- **旧备份中没有完成快照的子任务事项无法重新打开** —— 重新打开后最后一步恢复未完成，并正确保存。
- **导入时可选草稿字段、完成快照字段为空造成编辑崩溃** —— 保留有效内容，补齐缺失字段。导入后**立即恢复未确认提醒**，并**停止导入前的提醒播放**。
- **部分损坏事项恢复前必须成功备份原始数据**；**备份失败时停止恢复**，避免后续自动保存覆盖原始内容。
- **极限日期下完成重复事项导致日期溢出** —— 当前完成操作仍会保存，**无法生成下次时记录原因**。**ICS 在最大日期省略 `DTEND`**，使用标准的一天默认时长，避免导出零时长事件。
- **普通事项变化不再重建快捷栏**，保留图标控件与滚动位置；编辑图标、目标、名称、常用顺序时仍会更新。
- **单纯翻页、点选日历日期不再触发全工作区写盘和备份**；切换模式及未保存草稿仍正常保存。
- **发布包先复制并校验，再替换旧目录**；短暂文件占用**自动重试**，失败时**保留旧版**。**便携版 `Data` 随升级保留，不进入可分享的构建暂存包。**

### 为什么

这一批的共同点是**"用户看不出错，但数据已经不对了"**：备份失败后继续恢复、零时长 ICS 事件、翻页就写盘（放大磁盘磨损与备份噪声）。

---

## 本轮更新 · 日历、设置与导出

### 改了什么

- **顶部日历按钮直接切换「待办列表 / 日历模式」**，不再弹下拉菜单；再次点击返回列表。日历内容区增加「日历模式」标题，**底部不再保留日历、导出按钮**。
- **快捷图标能完整显示时隐藏左右箭头**；超出可用宽度才显示，到达两端时禁用对应方向。窗口缩放、增删快捷项后自动更新。
- **设置在内容区右侧展开**，与列表 / 日历并排。窄窗口临时加宽，收起恢复原宽度；**两侧可独立滚动**。设置按主题与字体、透明度与清晰度、到期提醒、事项与数据、窗口与启动分类；**设置面板本身始终保持可读**。
- **日历支持日 / 周 / 月 / 季度 / 年 / 全部。** 首次开启默认日视图，沿用待办行的进度、编辑、详情及完成操作；周按周一至周日展示，月为日期网格，季度 / 年为 3 / 12 个月概览。**周 / 月点选日期只筛选下方事项，保留整个日期网格**，再次点选恢复本范围；点击月份进入该月。支持前后翻页和回到今天。
- **各范围列表显示该范围全部事项**，包含已完成、从普通悬浮列表隐藏的事项；「全部」包含无日期事项。**日期归属依次取截止日期、开始日期、提醒日期**；**均不包含回收站**。超过 50 项可继续加载，**切换范围保留未提交的编辑草稿**。
- **「导出…」位于日历范围选项「全部」右侧。** 默认选中当前浏览 / 筛选范围，显示起止日期（含当天），也可选其他预设或自定义区间，再选 CSV / ICS。**导出不受已加载条数限制**；「全部」的 CSV 包含无日期事项，**ICS 只包含有日期事项**。
- **设置 → 事项与数据**提供独立的「导出完整数据 / 导入完整数据」，用于安装新版本、直接更换 EXE 或换电脑后的全量迁移，**兼容既有 JSON 备份**。
- **日历与普通待办共用同一悬浮窗和透明度资源**；背景、内容、文字分别控制。
- **移除悬浮窗面板、输入框、普通事项卡片原先额外叠加的透明系数**；内容背景设为 100% 时统一为实框；拖动透明度滑块时已打开的日历同步更新。
- **确认弹窗、编辑窗口和管理窗口使用不透明实色背景**；菜单、输入框和通用按钮统一为实色表面；**按钮悬停改为颜色反馈，不再连文字一起变淡**。桌面悬浮背景保留原主题渐变。
- 保留现有 **14 种浅色主题**、独立菜单 / 任务字体、完整色值框、颜色选择器、保存重试与编辑草稿。**窗口抓手改为九个点**，悬停显示手形。
- **管理窗口默认 960 × 650**，待办、便签与快捷启动、历史记录分开显示；选中页签不会缩小。**宽度最低 740**，所有输入页保留可滚动内容和底部保存按钮。
- **点待办右侧 ↗ 打开 480 像素宽的详情窗口**，集中查看日期、备注、子任务、重复规则与历史。
- **待办删除后进入回收站**，支持恢复和会话内撤销；**永久删除单独确认**。便签、快捷入口删除后也可撤销一次。
- **子任务支持命名与勾选**，进度由子任务计算；普通待办仍可用百分比或匿名步骤。完成后重新打开**会恢复原进度及勾选状态**。
- **提醒集中到一个窗口**，可直接完成、延后 10 分钟、查看详情或确认。**成功显示后才记为已送达**；未确认提醒会保存，重新启动可继续处理。
- **`Ctrl+Alt+N` 全局快速记录**，支持「明天 14:30 评审设计」。**此语法仅识别标题开头的「今天 / 明天 / 后天 + 可选时间 + 空格」。** 快捷键被占用会提示，仍可用 ＋ 按钮。
- **快捷入口**支持现有图标、上传图标、拖入桌面快捷方式、浏览文件和选择文件夹；保存时检查网址 / 目标；**不会在保存时自动启动目标**。
- **打开详情或管理面板时，悬浮窗与便签临时取消置顶**以免遮挡；关闭管理窗口后恢复原偏好。
- 加入**每显示器 DPI 清单与工作区边界约束**，修复自动高度窗口位置计算。
- **本地数据保留上一版和最近 14 个日期的自动快照。** 管理面板与托盘提供导出备份、恢复备份和打开数据目录。**恢复前另外保存当前工作区**；损坏 / 超大 / 未来版本备份会被拒绝。
- **发布包记录源码文件哈希、版本、基础提交、回归结果和发布文件哈希**；替换前保留旧包。

---

## 数据格式与迁移 · 格式 4

### 改了什么

- 数据格式升级为 **4**。迁移保留原有任务、便签、快捷入口、提醒设置和草稿；**旧完成事项用原更新时间补足完成时间**。
- 历史记录从升级后的操作开始记录，**最多保留最近 2000 条**。
- 每次覆盖保存前保留 `desk-todo-native.json.previous.json`；日期快照在同目录 `backups`。

### ⚠️ 需要说清的边界

- **完整 JSON 备份不包含外部声音或动画文件**；换电脑时需同时复制自定义提醒媒体。
- **CSV / ICS 不用于完整工作区恢复。**
- **快捷目标、自定义图标和提醒媒体保留原文件路径**；换电脑时需一并复制外部文件。
- **开机启动保持当前电脑的设置。**
- **关闭窗口收起到托盘，退出请使用托盘「退出」。**
- **提醒要求程序在运行**；电脑休眠 / 关机期间不能发出提醒，恢复运行后会处理过期提醒。**当前未注册到 Windows 通知中心。**
- 文字和内容极低透明度会受桌面壁纸影响；看不清时用「重置字体与透明度」，**不会删除待办或草稿**。

---

## 构建与验证

```powershell
dotnet build .\DeskTodoWidget.csproj -c Release
dotnet .\bin\Release\net10.0-windows\DeskTodoWidget.dll --self-test --test-report .validation_output\regression.json
.\build-native.ps1 -SourceRevision <基础提交> -SourceDirty
.\build-native.ps1 -Portable -SourceRevision <基础提交> -SourceDirty
```

- **需要 .NET 10 SDK 和 Windows；验证必须有交互式 Windows 桌面。**
- 回归检查使用**自动创建和清理的独立测试目录**，**不读写个人待办**。
- **受限环境若禁止 Windows 原子文件替换，需要在允许本地文件替换的测试环境运行。**
- `--allow-multiple --show-management --data-path <测试文件>` 用于独立演示。
  ⚠️ **全局快捷键和实例激活在 `--allow-multiple` 模式下不注册。**

### ⚠️ 本机跑 dotnet 的环境变量坑

沙箱 / agent shell 启动时会缺若干 Windows 环境变量，导致 `dotnet restore` / `build` / `nuget list source` 统一报：

```text
NuGet.targets(782,5): error : Value cannot be null. (Parameter 'path1')
```

根因在 `NuGetEnvironment.CalculateFolderPath` 拿到空路径。**与项目无关，任何 .NET 项目都会中招。** 先补：

```bash
export APPDATA='C:/Users/harold/AppData/Roaming' LOCALAPPDATA='C:/Users/harold/AppData/Local' \
  ProgramData='C:/ProgramData' ALLUSERSPROFILE='C:/ProgramData' ProgramFiles='C:/Program Files' \
  windir='C:/Windows' SystemRoot='C:/Windows' SystemDrive='C:' ComSpec='C:/Windows/System32/cmd.exe'
```

⚠️ **Git Bash 会吞掉参数里的反斜杠**——路径型参数（如 `--test-report .validation_output\x.json`）**必须写成正斜杠**，否则会静默生成到错误文件名。

---

## 设计依据

采用**按需显示详情、减少小窗导航占用、明确焦点与操作反馈**的原则，参考 2026 年检索时的 Microsoft 官方
[导航控件](https://learn.microsoft.com/en-us/windows/apps/design/controls/navigationview) 与
[通知设计](https://learn.microsoft.com/en-us/windows/apps/design/shell/tiles-and-notifications/toast-ux-guidance)。

**项目继续使用 WPF，没有引入联网服务。**
