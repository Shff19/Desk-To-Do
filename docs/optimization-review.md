# 11_DeskTodoWidget 优化评审与修复记录（2.20.4 → 2.20.5）

日期：2026-09-14

## 0. 基线与结论

| 项 | 结果 |
|---|---|
| `dotnet build -c Release` | 0 警告 / 0 错误 |
| `--self-test` 回归（修复前基线） | 32/32 套件通过 |
| `--self-test` 回归（修复后） | 32/32 套件通过（含新增断言） |

**结论**：全量审计（提醒调度 / 重复生成 / CSV·ICS 导出 / 日历布局 / 持久化 / 窗口生命周期 / 草稿恢复 / 并发写入）后，发现并修复 **1 个真实功能缺陷（P1 月度重复日期漂移）**；无 P0。子代理报出的其余高危告警经编译探针与逐用例实测**全部否定**（见第 3 节）。

## 1. 已修复 — P1 月度重复事项日期漂移

- **位置**：`Services/WorkspaceRuntime.cs` `NextOccurrenceDate`（原 129-138 行）+ `CreateNextOccurrence`
- **现象**：月度重复的下一期用 `AddMonths(1)` 从"上一期已收敛的日期"继续推算，31/30/29 日的事项经过短月后永久漂移。修复前实测链：

  ```
  2026-01-31 → 02-28 → 03-28 → 04-28 → 05-28 → 06-28 → …（不可逆）
  ```

- **修复**：
  - `Models/TodoTask.cs` 新增 `RepeatAnchorDay`（JSON 序列化，默认 0 → 旧数据零迁移，首次完成按当前截止日锚定）；`Clone`/`CopyFrom` 贯通；`Normalize` clamp 0–31。
  - `NextOccurrenceDate` 增加锚定日参数，月度推进改为"下一月首日 + min(锚定日, 当月天数)"：**1/31 → 2/28 → 3/31**。
  - 重锚定路径：编辑截止日期（`TryApplyEdit`）、重新选择"每月"规则（`SetRepeat`）按新可见日期重锚，避免旧锚定日覆盖用户的新选择。
  - 防御性加固：`CreateNextOccurrence` 生成的下一期显式清空 `DeletedAt`（当前所有完成路径均有 `IsDeleted` 门禁，原本不可触达，属排雷）。
- **极限日期行为不变**：9999-12-31 上 `AddMonths`/`AddDays` 仍抛 `ArgumentOutOfRangeException`，由 `CreateNextOccurrence` 捕获并记录"未生成下一次"，当前完成操作正常保存（`MaintenanceRegression` 极限日期套件保持通过，四种规则逐一实测）。
- **回归**：`WorkspaceRegression` 新增断言——静态锚定恢复 `Next(2032-02-29, Monthly, anchor=31) == 2032-03-31`；端到端链式完成两期后 `RepeatAnchorDay==31` 且日期恢复原日、下一期不进回收站；原"闰月 1/31→2/29"契约保持。
- **测试有效性**：旧实现对该静态断言必然返回 2032-03-29 → 断言失败，测试有效性由构造保证（变异验证）。

## 2. 建议执行顺序（已全部执行）

| 顺序 | 项 | 风险 | 状态 |
|---|---|---|---|
| 1 | 月度锚定修复 + 回归 | 低（旧数据零迁移，默认值兜底） | ✅ 已完成 |
| 2 | `DeletedAt` 排雷 | 零 | ✅ 已完成 |
| 3 | 版本 2.20.5 + README | 零 | ✅ 已完成 |

## 3. 已核对并否定的假设（防止重复排查）

1. ❌ **"提醒重复投递"**：`ReminderSchedule.cs:7` 的 `delivered != DueAt(...)` 被报为"装箱 DateTime 引用比较 → 每 45 秒重新弹窗"。编译探针实测：`DateTime != DateTime?` 编译为**提升后的值比较**，不装箱；未投递/已投递/改期三场景语义全部正确。C# 仅在操作数静态类型为 `object` 时才走引用比较。
2. ❌ **"切换主题后快捷图标不刷新"**：`ShortcutIcons.Create` 返回的 `TextBlock` 无显式 `Foreground`，随窗口级 `TextBrush`（`SetWindowBrush` 原地改同一 `SolidColorBrush` 实例）继承刷新，主题切换即时生效。
3. ❌ **"CSV 公式注入防护对前导空白失效"**：逐用例复测（`\t` `\r` `\n` `\v` `\f` 空格），`"\t'=cmd"` 剥离前导空白后首字符即防触发撇号，防护对所有前导空白有效。
4. ❌ **"详情窗口孤儿引用丢数据"**：`PermanentlyDeleteTask` 同步关闭详情窗口；全部操作入口有 `IsDeleted` 门禁，不存在孤儿写入路径。
5. ❌ **"FitDialog MaxWidth 跨显示器受限"**：9 个调用点全部在 `Loaded`（每次显示重算），按当前显示器重新取值。
6. ✅ **ICS/CSV 导出核对无误**：转义顺序（`\` → 换行 → `;` `,`）、RFC 5545 75 字节折行（续行前导空格计入）、`DateTime.MaxValue` 省略 DTEND、CSV 带 BOM / ICS 不带 BOM、`\r\n` 行尾均正确。

## 4. 低优先级备忘（未改动）

- **P3**：`--allow-multiple` 演示模式下 `ThemedWindows.Settings` 静态闭包被第二个实例抢占，双实例互串主题；单实例生产不受影响。如需修：`Dispose` 按属主注销。
- **P3**：`ReminderPlayback` 旧窗口 `Closed` 回调与新窗口赋值的理论时序竞态（SUSPECTED，未复现；`_loadTimer` 12 秒兜底存在）。

## 5. 改动文件

| 文件 | 改动 |
|---|---|
| `Services/WorkspaceRuntime.cs` | `NextOccurrenceDate` 锚定日参数 + `NextMonthly`；`CreateNextOccurrence` 传递/持久化锚定日、清 `DeletedAt`；`SetRepeat` 重锚定 |
| `Models/TodoTask.cs` | 新增 `RepeatAnchorDay`；`Clone`/`CopyFrom` 贯通；`TryApplyEdit` 改截止日重锚定；`Normalize` clamp |
| `Services/WorkspaceRegression.cs` | 新增月度锚定断言与端到端链式用例 |
| `DeskTodoWidget.csproj` | 版本 2.20.4 → 2.20.5 |
| `README.md` | 2.20.5 修复说明 |

## 6. 复现方式

```powershell
dotnet build .\DeskTodoWidget.csproj -c Release
dotnet .\bin\Release\net10.0-windows\DeskTodoWidget.dll --self-test --test-report .validation_output\regression.json
# 修复前漂移复现：月重复事项截止 2026-01-31，连续完成观察下一期日期
```
