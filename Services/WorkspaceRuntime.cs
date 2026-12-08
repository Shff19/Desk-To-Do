using System.Windows;
using System.Windows.Interop;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    private Action? _undoAction;
    private readonly Dictionary<Guid, TaskDetailsWindow> _detailWindows = [];
    private readonly Dictionary<Guid, JobDetailsWindow> _jobDetailWindows = [];
    private ReminderCenterWindow? _reminderCenter;
    private QuickCaptureHotkey? _quickCaptureHotkey;
    public bool CanUndo => _undoAction is not null || CanUndoCompletion;
    public string UndoLabel { get; private set; } = "撤销";
    public bool ShouldFloatOnTop => State.Settings.WidgetAlwaysOnTop && !HasManagementSurface;
    private bool HasManagementSurface => ManagementWindow is { IsVisible: true, WindowState: not WindowState.Minimized }
        || _detailWindows.Values.Any(w => w.IsVisible && w.WindowState != WindowState.Minimized)
        || _jobDetailWindows.Values.Any(w => w.IsVisible && w.WindowState != WindowState.Minimized);
    public bool ShouldNoteBeTopmost(StickyNote note) => note.PinOnTop && !HasManagementSurface;

    private void RecordActivity(TodoTask task, string action, string details = "") => State.TaskActivities.Add(new()
        { TaskId = task.Id, Title = task.Title, Action = action, Details = details });

    public void CommitTaskChange(TodoTask task, bool wasCompleted, string action)
    {
        task.UpdatedAt = DateTime.Now;
        if (!wasCompleted && task.IsCompleted)
        {
            task.CompletedAt = DateTime.Now;
            TrackCompletion(task);
            CloseTaskReminder(task.Id);
            CreateNextOccurrence(task);
        }
        else if (!task.IsCompleted) task.CompletedAt = null;
        RecordActivity(task, action, $"{task.StatusText} · {task.Progress}%");
    }

    public void RestoreTask(TodoTask task)
    {
        if (!State.Tasks.Contains(task) || !task.IsDeleted) return;
        task.DeletedAt = null; task.UpdatedAt = DateTime.Now;
        RecordActivity(task, "从回收站恢复");
        SaveAndRefresh();
        Announce("已恢复：" + task.Title, task.Id);
    }

    private void PermanentlyDeleteTask(TodoTask task)
    {
        if (ThemedMessageBox.Show($"永久删除“{task.Title}”？可从本地备份恢复。", "永久删除", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        RecordActivity(task, "永久删除");
        State.Tasks.Remove(task); State.InlineDrafts.Remove(task.Id);
        _undoAction = null;
        if (_detailWindows.TryGetValue(task.Id, out var window)) window.Close();
        SaveAndRefresh();
    }

    private void SetUndo(Action action, string label)
    {
        _undoCompletionId = null;
        _undoAction = action; UndoLabel = label;
        Notice = label + " · 可撤销";
    }
    public void UndoLastAction()
    {
        if (_undoAction is not { } action) { UndoCompletion(); return; }
        _undoAction = null; action(); SaveAndRefresh(); RefreshDesktopNotes(); Announce("已撤销上一次操作。");
    }

    public void AddChecklistItem(TodoTask task, string title)
    {
        if (task.IsDeleted || string.IsNullOrWhiteSpace(title) || task.Checklist.Count >= 99) return;
        var wasCompleted = task.IsCompleted;
        // Give existing anonymous steps names before enabling the checklist.
        if (task.Checklist.Count == 0 && task.StepTotal > 0)
            for (var i = 0; i < task.StepTotal; i++) task.Checklist.Add(new() { Title = $"步骤 {i + 1}", Done = i < task.StepCurrent });
        if (task.Checklist.Count >= 99) return;
        task.Checklist.Add(new() { Title = title.Trim() }); task.Normalize();
        CommitTaskChange(task, wasCompleted, "添加子任务"); SaveAndRefresh();
    }
    public void SetChecklistDone(TodoTask task, ChecklistItem item, bool done)
    {
        if (task.IsDeleted || !task.Checklist.Contains(item) || item.Done == done) return;
        var wasCompleted = task.IsCompleted;
        if (!wasCompleted) task.RememberCompletionState();
        item.Done = done; task.Normalize();
        if (!task.IsCompleted && task.StepCurrent > 0 && task.Status == TodoStatus.NotStarted) task.Status = TodoStatus.InProgress;
        CommitTaskChange(task, wasCompleted, done ? "完成子任务" : "重新打开子任务"); SaveAndRefresh();
    }
    public void RemoveChecklistItem(TodoTask task, ChecklistItem item)
    {
        if (task.IsDeleted || !task.Checklist.Contains(item)) return;
        var wasCompleted = task.IsCompleted;
        task.RememberCompletionState(); task.Checklist.Remove(item);
        if (task.Checklist.Count == 0) { task.StepTotal = 0; task.StepCurrent = 0; }
        task.Normalize(); CommitTaskChange(task, wasCompleted, "删除子任务"); SaveAndRefresh();
    }
    public void SetRepeat(TodoTask task, RepeatRule repeat)
    {
        if (task.IsDeleted || task.Repeat == repeat) return;
        task.Repeat = repeat; task.UpdatedAt = DateTime.Now;
        // Re-anchor monthly and yearly repeats to the currently visible due date whenever the
        // rule is chosen, so the anchor matches what the user sees instead of a stale earlier value.
        // Other rules clear the anchor so a previous monthly day cannot leak into the next rule.
        task.SyncRepeatAnchor();
        RecordActivity(task, "修改重复规则", RepeatRules.Label(repeat)); SaveAndRefresh();
    }
    private void CreateNextOccurrence(TodoTask task)
    {
        if (task.Repeat == RepeatRule.None || task.NextOccurrenceId.HasValue) return;
        DateTime date;
        DateTime? start, reminder;
        // Monthly repeats anchor on the original day of the month; a task that has not
        // been anchored yet (older data) anchors on its current due day on first completion.
        var anchorDay = task.RepeatAnchorDay > 0 ? task.RepeatAnchorDay : (task.DueDate ?? DateTime.Today).Day;
        var anchorMonth = task.RepeatAnchorMonth is >= 1 and <= 12
            ? task.RepeatAnchorMonth
            : (task.DueDate ?? DateTime.Today).Month;
        try
        {
            date = NextOccurrenceDate(task.DueDate ?? DateTime.Today, task.Repeat, DateTime.Today, anchorDay, anchorMonth);
            var shift = date.Date - (task.DueDate ?? DateTime.Today).Date;
            start = task.StartDate?.Add(shift); reminder = task.ReminderAt?.Add(shift);
        }
        catch (ArgumentOutOfRangeException)
        {
            // Finishing the current task must still succeed at the supported
            // calendar boundary, even when no valid next occurrence exists.
            RecordActivity(task, "未生成下一次重复待办", "下一次日期超出支持范围，当前事项已完成。");
            return;
        }
        var next = task.Clone(); next.Id = Guid.NewGuid(); next.NextOccurrenceId = null;
        next.Status = TodoStatus.NotStarted; next.CompletedAt = null; next.BeforeCompletion = null;
        next.Progress = 0; next.StepCurrent = 0; next.ReminderSent = false;
        // DeletedAt is inert today (every completion path guards IsDeleted) but clearing it keeps
        // the clone from ever carrying a recycle-bin timestamp into a fresh occurrence.
        next.DeletedAt = null; next.RepeatAnchorDay = anchorDay;
        next.RepeatAnchorMonth = task.Repeat == RepeatRule.Yearly ? anchorMonth : 0;
        foreach (var item in next.Checklist) item.Done = false;
        next.DueDate = date; next.StartDate = start; next.ReminderAt = reminder;
        next.CreatedAt = next.UpdatedAt = DateTime.Now;
        task.NextOccurrenceId = next.Id; State.Tasks.Add(next);
        RecordActivity(next, "生成下一次重复待办", "来自：" + task.Title);
    }
    internal static DateTime NextOccurrenceDate(DateTime scheduled, RepeatRule repeat, DateTime completed, int anchorDayOfMonth = 0, int anchorMonth = 0)
    {
        var date = scheduled.Date;
        // Monthly repeats keep firing on the ORIGINAL day of the month (the anchor) instead of
        // stepping from the previous, already-clamped occurrence. Without an explicit anchor,
        // "every month on the 31st" silently becomes the 28th after February and keeps drifting.
        // The anchor is carried on the task so it survives the clamped intermediate occurrences.
        // Yearly repeats do the same with the original month, so Feb 29 returns in the next leap year.
        var anchorDay = anchorDayOfMonth > 0 ? anchorDayOfMonth : date.Day;
        do
        {
            date = repeat switch
            {
                RepeatRule.Weekly => date.AddDays(7),
                RepeatRule.Biweekly => date.AddDays(14),
                RepeatRule.Monthly => NextMonthly(date, anchorDay),
                RepeatRule.Yearly => NextYearly(date, anchorMonth, anchorDay),
                _ => date.AddDays(1)
            };
            if (repeat == RepeatRule.Weekdays) while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) date = date.AddDays(1);
        } while (date <= completed.Date);
        return date;
    }

    /// <summary>Advances one month from <paramref name="from"/> and clamps onto
    /// <paramref name="anchorDayOfMonth"/>, or the target month's last day when it is shorter.</summary>
    private static DateTime NextMonthly(DateTime from, int anchorDayOfMonth)
    {
        var firstOfNextMonth = new DateTime(from.Year, from.Month, 1).AddMonths(1);
        return new DateTime(firstOfNextMonth.Year, firstOfNextMonth.Month,
            Math.Min(anchorDayOfMonth, DateTime.DaysInMonth(firstOfNextMonth.Year, firstOfNextMonth.Month)));
    }

    /// <summary>Advances one year and clamps onto the original month and day.
    /// Feb 29 lands on Feb 28 in a non-leap year, then returns to Feb 29 at the next leap year.</summary>
    private static DateTime NextYearly(DateTime from, int anchorMonth, int anchorDay)
    {
        var month = anchorMonth is >= 1 and <= 12 ? anchorMonth : from.Month;
        var day = anchorDay is >= 1 and <= 31 ? anchorDay : from.Day;
        var year = from.Year + 1;
        if (year > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(from));
        }

        return new DateTime(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));
    }

    public void RescheduleDueDate(TodoTask task, DateTime due)
    {
        due = due.Date;
        if (task.IsDeleted || task.DueDate?.Date == due)
        {
            return;
        }

        if (task.StartDate is { } start && due < start.Date)
        {
            Announce("截止日期不能早于开始日期。");
            return;
        }

        if (task.ReminderAt is { } reminder && task.DueDate is { } previous && reminder.Date == previous.Date)
        {
            task.ReminderAt = due.Add(reminder.TimeOfDay);
        }

        task.DueDate = due;
        if (task.Repeat is RepeatRule.Monthly or RepeatRule.Yearly)
        {
            task.RepeatAnchorDay = due.Day;
            task.RepeatAnchorMonth = task.Repeat == RepeatRule.Yearly ? due.Month : 0;
        }

        task.UpdatedAt = DateTime.Now;
        RecordActivity(task, "调整截止日期", due.ToString("yyyy/M/d", CultureInfo.InvariantCulture));
        SaveAndRefresh();
    }
    public void ShowTaskDetails(TodoTask task)
    {
        if (!_detailWindows.TryGetValue(task.Id, out var window))
        {
            window = new TaskDetailsWindow(this, task) { Icon = ManagementWindow?.Icon }; _detailWindows.Add(task.Id, window);
            window.Closed += (_, _) => { _detailWindows.Remove(task.Id); RefreshWindowLayers(); };
            window.StateChanged += (_, _) => RefreshWindowLayers();
        }
        window.Show(); window.WindowState = WindowState.Normal;
        RefreshWindowLayers(); window.Activate();
    }
    private void RefreshWindowLayers()
    {
        if (WidgetWindow is not null) WidgetWindow.Topmost = ShouldFloatOnTop;
        foreach (var pair in _noteWindows)
            if (State.Notes.FirstOrDefault(n => n.Id == pair.Key) is { } note) pair.Value.Topmost = ShouldNoteBeTopmost(note);
    }
    public void OpenAppearanceSettings()
    {
        WidgetWindow?.ShowSettingsPanel();
    }
    private void RegisterQuickCaptureHotkey()
    {
        if (WidgetWindow is null || !_enableSystemIntegration) return;
        _quickCaptureHotkey = new(new WindowInteropHelper(WidgetWindow).Handle, () => WidgetWindow.ShowQuickCapture());
        if (!_quickCaptureHotkey.Registered) Announce("Ctrl+Alt+N 已被其他程序占用，仍可点击 ＋ 新建待办。");
    }
    private void DisposeWorkspaceTools()
    {
        _quickCaptureHotkey?.Dispose();
        _reminderCenter?.Close();
        foreach (var window in _detailWindows.Values.ToArray()) window.Close();
        foreach (var window in _jobDetailWindows.Values.ToArray()) window.Close();
    }
}
