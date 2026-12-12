using System.Windows;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal sealed record WorkspaceHit(
    string Group,
    string Label,
    string Keywords,
    Action Open,
    Action? CompleteAction = null,
    Action? FocusAction = null)
{
    // The displayed label may include status, the parent title or elapsed time.
    internal string? Title { get; init; }
}

internal static class PaletteMatcher
{
    internal static int Score(WorkspaceHit hit, string query, string[] tokens)
    {
        if (string.Equals(hit.Title ?? hit.Label, query, StringComparison.OrdinalIgnoreCase)) return 120 * tokens.Length;
        var total = 0;
        foreach (var token in tokens)
        {
            var rank = ScoreToken(hit.Label, hit.Keywords, token);
            if (rank < 0) return -1;
            total += rank;
        }
        return total;
    }

    private static int ScoreToken(string label, string keywords, string token)
    {
        var labelIndex = label.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (labelIndex == 0) return 90;
        if (labelIndex > 0)
        {
            return IsBoundary(label[labelIndex - 1]) ? 70 : 50;
        }

        if (!string.IsNullOrEmpty(keywords))
        {
            var keyIndex = keywords.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (keyIndex >= 0)
            {
                return keyIndex == 0 || keywords[keyIndex - 1] is '\n' or ' ' ? 35 : 25;
            }
        }

        if (IsAsciiAlphaNumeric(token) && token.Length >= 2 && IsOrderedSubsequence(label, token))
        {
            return 15;
        }

        return -1;
    }

    private static bool IsBoundary(char ch) => char.IsWhiteSpace(ch) || ch is '·' or '/' or '-' or '_' or ':' or '：' or '（' or '(';

    private static bool IsAsciiAlphaNumeric(string text)
    {
        foreach (var ch in text)
        {
            if (!char.IsAsciiLetterOrDigit(ch)) return false;
        }
        return true;
    }

    private static bool IsOrderedSubsequence(string source, string pattern)
    {
        var cursor = 0;
        for (var i = 0; i < source.Length && cursor < pattern.Length; i++)
        {
            if (char.ToUpperInvariant(source[i]) == char.ToUpperInvariant(pattern[cursor]))
            {
                cursor++;
            }
        }
        return cursor == pattern.Length;
    }
}

internal static class PaletteQuery
{
    internal static List<WorkspaceHit> Filter(IReadOnlyList<WorkspaceHit> entries, string? rawQuery, Action<string>? quickAdd = null)
    {
        var trimmed = (rawQuery ?? string.Empty).Trim();
        var commandsOnly = false;
        if (trimmed.Length > 0 && trimmed[0] is '+' or '＋' && quickAdd is not null)
        {
            var body = trimmed[1..].Trim();
            if (body.Length == 0) return [];
            return [new WorkspaceHit("创建", $"快速新建待办：「{body}」", body, () => quickAdd(body))];
        }

        if (trimmed.Length > 0 && trimmed[0] is '>' or '＞')
        {
            commandsOnly = true;
            trimmed = trimmed[1..].Trim();
        }

        if (trimmed.Length == 0)
            return commandsOnly ? entries.Where(hit => hit.Group is "操作" or "主题").ToList() : entries.ToList();

        var tokens = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var scored = new List<(WorkspaceHit Hit, int Score, int Order)>();
        for (var i = 0; i < entries.Count; i++)
        {
            var hit = entries[i];
            if (commandsOnly && hit.Group is not ("操作" or "主题")) continue;
            var score = PaletteMatcher.Score(hit, trimmed, tokens);
            if (score < 0) continue;
            scored.Add((hit, score, i));
        }

        // ListCollectionView groups in order of first appearance. Rank before grouping so
        // an exact task match wins over e.g. a command that only contains the search term.
        scored.Sort(static (left, right) =>
        {
            var scoreCmp = right.Score.CompareTo(left.Score);
            return scoreCmp != 0 ? scoreCmp : left.Order.CompareTo(right.Order);
        });

        var result = scored.Select(item => item.Hit).ToList();
        if (!commandsOnly && trimmed.Length > 0 && result.Count == 0 && quickAdd is not null)
        {
            result.Add(new WorkspaceHit("创建", $"快速新建待办：「{trimmed}」", trimmed, () => quickAdd(trimmed)));
        }
        return result;
    }
}

public sealed partial class AppRuntime
{
    internal void ShowWorkspaceSearch(Window? owner)
    {
        if (owner?.IsVisible != true) owner = null;
        var dialog = new WorkspaceSearchWindow(BuildSearchEntries(), QuickAddFromPalette)
        {
            Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Topmost = owner?.Topmost == true || (WidgetWindow?.IsVisible == true && WidgetWindow.Topmost)
        };
        if (dialog.ShowDialog() == true) dialog.ChosenAction?.Invoke();
    }

    private void QuickAddFromPalette(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return;
        var parsed = QuickCaptureParser.Analyze(rawText, null, string.Empty, DateTime.Today);
        var created = AddQuickTask(parsed, null);
        Announce("已添加：" + created.Title, created.Id);
    }

    internal List<WorkspaceHit> BuildSearchEntries()
    {
        var entries = new List<WorkspaceHit>();
        if (IsFocusActive && FocusedTask is { } focused)
        {
            var toggleLabel = IsFocusRunning ? "暂停当前专注" : "继续当前专注";
            var clock = FocusDuration.FormatClock(FocusDisplaySeconds);
            entries.Add(new("操作", $"{toggleLabel} · {focused.Title}（{clock}）", "focus pomodoro timer pause resume 计时 番茄钟", ToggleFocusPause));
            entries.Add(new("操作", $"结束并保存专注 · {focused.Title}", "focus stop save 停止 计时 耗时", () => StopFocus()));
            entries.Add(new("操作", $"完成当前专注待办 · {focused.Title}", "focus complete done 勾选", CompleteFocusedTask));
        }

        entries.Add(new("操作", "打开我的今天", "个人计划 myday", () => WidgetWindow?.ShowPersonalView("myday")));
        entries.Add(new("操作", "打开个人待整理", "收件箱 inbox", () => WidgetWindow?.ShowPersonalView("inbox")));
        entries.Add(new("操作", "安排今天的工作时段", "日历 排程 schedule", () => WidgetWindow?.ShowDaySchedule()));
        entries.Add(new("操作", State.Settings.CalendarModeEnabled ? "返回待办列表" : "切换到日历模式", "calendar list 视图", () => WidgetWindow?.ToggleCalendarModeFromCommand()));
        entries.Add(new("操作", "快速记录待办", "new add quick capture 新建", () => WidgetWindow?.ShowQuickCapture()));
        entries.Add(new("操作", "新建待办（完整窗口）", "create task editor 创建", CreateTask));
        entries.Add(new("操作", "新建桌面便签", "sticky note 创建", CreateNote));
        entries.Add(new("操作", "新建快捷入口", "shortcut link 创建", CreateShortcut));
        entries.Add(new("操作", "查看今日（日期事项）", "today view 筛选", () => WidgetWindow?.ShowPersonalView("today")));
        entries.Add(new("操作", "查看逾期待办", "overdue view 筛选", () => WidgetWindow?.ShowPersonalView("overdue")));
        entries.Add(new("操作", "查看未来 7 天", "week upcoming view 筛选", () => WidgetWindow?.ShowPersonalView("week")));
        entries.Add(new("操作", "查看无日期待办", "undated view 筛选", () => WidgetWindow?.ShowPersonalView("undated")));
        entries.Add(new("操作", "查看全部待办", "all view 筛选", () => WidgetWindow?.ShowPersonalView("all")));
        entries.Add(new("操作", "打开事项管理面板", "management dashboard 工作台", ShowManagementWindow));
        entries.Add(new("操作", "打开外观与设置", "settings preferences 透明度 字体", OpenAppearanceSettings));
        entries.Add(new("操作", "备份与恢复", "backup restore export import 数据", ShowDataTools));
        entries.Add(new("操作", State.Settings.WidgetAlwaysOnTop ? "取消窗口置顶" : "开启窗口置顶", "topmost pin 悬浮", ToggleAlwaysOnTop));
        entries.Add(new("操作", State.Settings.WidgetLocked ? "解锁悬浮窗位置" : "锁定悬浮窗位置", "lock move 拖动", ToggleWidgetLock));
        entries.Add(new("操作", "工作模式：自动（随作业单切换）", "mode auto workspace", () => SetWorkspaceMode("auto")));
        entries.Add(new("操作", "工作模式：仅个人待办（极简）", "mode personal focus minimal", () => SetWorkspaceMode("personal")));
        entries.Add(new("操作", "工作模式：作业台优先", "mode jobs workspace", () => SetWorkspaceMode("jobs")));
        if (CanUndo)
        {
            entries.Add(new("操作", $"撤销：{UndoLabel}（剩余 {UndoDepth} 步）", "undo revert 回退", UndoLastAction));
        }

        foreach (var task in State.Tasks.Where(t => !t.IsDeleted).OrderBy(t => t.IsCompleted).ThenByDescending(t => t.UpdatedAt))
        {
            var taskId = task.Id;
            var suffix = task.IsCompleted
                ? " · 已完成"
                : _focusTaskId == taskId
                    ? (IsFocusRunning ? " · ● 专注中" : " · ⏸ 专注已暂停")
                    : string.Empty;
            var liveSeconds = GetLiveTrackedSeconds(task);
            if (liveSeconds > 0) suffix += $" · ⏱ {FocusDuration.FormatCompact(liveSeconds)}";
            Action? completeAction = task.IsCompleted ? null : () => RunTaskCommand(taskId, item => ToggleTaskCompleted(item, true));
            Action? focusAction = task.IsCompleted ? null : () => RunTaskCommand(taskId, item => StartFocus(item, 25));
            entries.Add(new("待办", task.Title + suffix,
                string.Join('\n', task.Project, task.Category, task.Notes, task.SourceTarget),
                () => OpenSearchTask(taskId, null),
                completeAction,
                focusAction) { Title = task.Title });
            foreach (var step in task.Checklist)
                entries.Add(new("子任务", $"{step.Title} · {task.Title}" + (step.Done ? " · 已完成" : ""),
                    task.Project, () => OpenSearchTask(taskId, step.Id)) { Title = step.Title });
        }
        var eventsByJob = State.Events.ToLookup(e => e.JobId);
        foreach (var job in State.Jobs)
        {
            var terms = new[] { job.Client, job.Project, job.Source, job.LanguagePair, job.Origin, job.VolumeText }
                .Concat(job.MissingFiles).Concat(job.ReceivedFiles)
                .Concat(eventsByJob[job.Id].Select(e => e.Detail));
            entries.Add(new("作业单", JobText.Label(job), string.Join('\n', terms), () => ShowJobDetails(job.Id)));
        }
        foreach (var shortcut in State.Shortcuts)
            entries.Add(new("快捷入口", shortcut.Name, shortcut.Target,
                () => LaunchShortcut(State.Shortcuts.FirstOrDefault(s => s.Id == shortcut.Id))));
        foreach (var note in State.Notes)
            entries.Add(new("便签", note.Title, note.Content, () => EditNote(State.Notes.FirstOrDefault(n => n.Id == note.Id))));
        foreach (var choice in WidgetThemeCatalog.ThemeChoices)
        {
            var key = choice.Key;
            var active = string.Equals(State.Settings.WidgetTheme, key, StringComparison.OrdinalIgnoreCase);
            entries.Add(new("主题", $"切换主题：{choice.Label}" + (active ? " · 当前" : ""),
                $"theme color 配色 {key} {choice.Label}",
                () => ApplyThemeFromCommand(key)));
        }
        return entries;
    }

    private void RunTaskCommand(Guid taskId, Action<TodoTask> action)
    {
        var task = State.Tasks.FirstOrDefault(t => t.Id == taskId && !t.IsDeleted);
        if (task is not null) action(task);
    }

    private void SetWorkspaceMode(string mode)
    {
        State.Settings.WorkspaceMode = mode;
        SaveAndRefresh();
    }

    private void ApplyThemeFromCommand(string themeKey)
    {
        State.Settings.WidgetTheme = themeKey;
        SaveAndRefresh();
    }

    private void OpenSearchTask(Guid taskId, Guid? stepId)
    {
        var task = State.Tasks.FirstOrDefault(t => t.Id == taskId && !t.IsDeleted);
        if (task is null) return;
        ShowTaskDetails(task);
        if (stepId is { } id) _detailWindows[taskId].RevealStep(id);
    }
}
