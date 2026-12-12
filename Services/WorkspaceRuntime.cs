using System.Windows;
using System.Windows.Interop;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    private const int MaxUndoSteps = 10;
    private readonly List<(Action Undo, string Label, Guid? CompletionTaskId, DateTime CompletionVersion)> _undoStack = [];
    private readonly Dictionary<Guid, TaskDetailsWindow> _detailWindows = [];
    private readonly Dictionary<Guid, JobDetailsWindow> _jobDetailWindows = [];
    private ReminderCenterWindow? _reminderCenter;
    private QuickCaptureHotkey? _quickCaptureHotkey;
    public bool CanUndo => _undoStack.Count > 0;
    public int UndoDepth => _undoStack.Count;
    public string UndoLabel => _undoStack.Count > 0 ? _undoStack[^1].Label : "撤销";
    public bool ShouldFloatOnTop => State.Settings.WidgetAlwaysOnTop && !HasManagementSurface;
    private bool HasManagementSurface => ManagementWindow is { IsVisible: true, WindowState: not WindowState.Minimized }
        || _detailWindows.Values.Any(w => w.IsVisible && w.WindowState != WindowState.Minimized)
        || _jobDetailWindows.Values.Any(w => w.IsVisible && w.WindowState != WindowState.Minimized);
    public bool ShouldNoteBeTopmost(StickyNote note) => note.PinOnTop && !HasManagementSurface;

    private void RecordActivity(TodoTask task, string action, string details = "") => State.TaskActivities.Add(new()
        { TaskId = task.Id, Title = task.Title, Action = action, Details = details });

    public void CommitTaskChange(TodoTask task, bool wasCompleted, string action)
    {
        if (!wasCompleted && task.IsCompleted)
        {
            EndFocusForTask(task.Id, discardUnflushed: false);
        }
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
        EndFocusForTask(task.Id, discardUnflushed: true);
        State.Tasks.Remove(task); State.InlineDrafts.Remove(task.Id);
        _undoStack.RemoveAll(entry => entry.CompletionTaskId == task.Id);
        if (_detailWindows.TryGetValue(task.Id, out var window)) window.Close();
        SaveAndRefresh();
    }

    private void PushUndo(Action action, string label, Guid? completionTaskId = null, DateTime completionVersion = default)
    {
        if (_undoStack.Count >= MaxUndoSteps)
        {
            _undoStack.RemoveAt(0);
        }
        _undoStack.Add((action, label, completionTaskId, completionVersion));
    }

    private void SetUndo(Action action, string label)
    {
        PushUndo(action, label);
        Notice = label + " · 可撤销";
        NoticeTaskId = null;
    }
    public void UndoLastAction()
    {
        if (_undoStack.Count == 0)
        {
            return;
        }

        var entry = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        if (entry.CompletionTaskId is { } taskId)
        {
            var task = State.Tasks.FirstOrDefault(t => t.Id == taskId && !t.IsDeleted && t.IsCompleted && t.UpdatedAt == entry.CompletionVersion && t.BeforeCompletion is not null);
            if (task is null)
            {
                Announce("事项已被修改，无法撤销该次完成。");
                return;
            }
            ToggleTaskCompleted(task, false);
            Announce("已恢复完成前的状态和进度。");
            return;
        }

        entry.Undo();
        SaveAndRefresh();
        RefreshDesktopNotes();
        Announce("已撤销：" + entry.Label);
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
        next.Plan = null;
        next.NeedsTriage = false;
        next.Status = TodoStatus.NotStarted; next.CompletedAt = null; next.BeforeCompletion = null;
        next.Progress = 0; next.StepCurrent = 0; next.ReminderSent = false; next.TrackedSeconds = 0;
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
        _quickCaptureHotkey?.Dispose();
        _quickCaptureHotkey = null;
        var spec = State.Settings.QuickCaptureHotkey;
        if (string.Equals(spec, "None", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        var handle = new WindowInteropHelper(WidgetWindow).Handle;
        if (handle == IntPtr.Zero) return;
        _quickCaptureHotkey = new(handle, WidgetWindow.ShowQuickCaptureFromHotkey, spec);
        if (!_quickCaptureHotkey.Registered && !string.IsNullOrEmpty(_quickCaptureHotkey.DisplayName))
        {
            Announce($"{_quickCaptureHotkey.DisplayName} 已被其他程序占用，可在设置中更换快捷键或点击 ＋ 新建待办。");
        }
    }

    public void ApplyQuickCaptureHotkey(string spec)
    {
        State.Settings.QuickCaptureHotkey = string.IsNullOrWhiteSpace(spec) ? "Ctrl+Alt+N" : spec.Trim();
        RegisterQuickCaptureHotkey();
        SaveAndRefresh();
    }
    private void DisposeWorkspaceTools()
    {
        _quickCaptureHotkey?.Dispose();
        _reminderCenter?.Close();
        foreach (var window in _detailWindows.Values.ToArray()) window.Close();
        foreach (var window in _jobDetailWindows.Values.ToArray()) window.Close();
    }
}
