using System.Globalization;
using System.Text.Json.Serialization;

namespace DeskTodoWidget.Models;

public enum TodoStatus
{
    NotStarted,
    InProgress,
    Completed,
    Blocked
}

public enum TodoPriority
{
    Low,
    Normal,
    High,
    Urgent
}

public sealed class TodoTask : ObservableObject, IJsonOnDeserializing, IJsonOnDeserialized
{
    private bool _deserializing;
    private string _title = string.Empty;
    private string _project = string.Empty;
    private string _category = string.Empty;
    private string _notes = string.Empty;
    private DateTime? _startDate;
    private DateTime? _dueDate;
    private DateTime? _reminderAt;
    private int _progress;
    private int _stepCurrent;
    private int _stepTotal;
    private TodoStatus _status;
    private TodoPriority _priority = TodoPriority.Normal;
    private bool _showOnWidget = true;
    private bool _reminderSent;
    private int _trackedSeconds;
    private DateTime _createdAt = DateTime.Now;
    private DateTime _updatedAt = DateTime.Now;

    private bool _isReminderHighlighted;
    [JsonIgnore] public bool IsReminderHighlighted { get => _isReminderHighlighted; set => SetField(ref _isReminderHighlighted,value); }
    public CompletionSnapshot? BeforeCompletion { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public RepeatRule Repeat { get; set; }
    public Guid? NextOccurrenceId { get; set; }
    // Original day of the month for Monthly repeats. Clamped occurrences (31 -> Feb 28) would
    // otherwise become the new stepping point and the schedule would drift permanently.
    // 0 means "not anchored"; the first completion then anchors on the current due day.
    public int RepeatAnchorDay { get; set; }
    // Month (1-12) for yearly repeats. 0 means "not anchored"; the first completion
    // then anchors on the current due month. Kept separate so a short February
    // cannot become the new yearly month.
    public int RepeatAnchorMonth { get; set; }
    public List<ChecklistItem> Checklist { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NeedsTriage { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DayPlan? Plan { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceTarget { get; set; }
    [JsonIgnore] public ChecklistItem? NextStep => IsCompleted ? null : Checklist.FirstOrDefault(item => !item.Done && !string.IsNullOrWhiteSpace(item.Title));
    [JsonIgnore] public bool IsDeleted => DeletedAt.HasValue;
    public void RememberCompletionState() => BeforeCompletion = new() { Status = Status, Progress = Progress, StepCurrent = StepCurrent, StepTotal = StepTotal, CompletedChecklistIds = Checklist.Where(item => item.Done).Select(item => item.Id).ToList() };
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title
    {
        get => _title;
        set => SetField(ref _title, value ?? string.Empty);
    }

    public string Project
    {
        get => _project;
        set => SetField(ref _project, value ?? string.Empty);
    }

    public string Category
    {
        get => _category;
        set => SetField(ref _category, value ?? string.Empty);
    }

    public string Notes
    {
        get => _notes;
        set => SetField(ref _notes, value ?? string.Empty);
    }

    public DateTime? StartDate
    {
        get => _startDate;
        set
        {
            if (SetField(ref _startDate, value))
            {
                OnPropertyChanged(nameof(DateRangeText));
                OnPropertyChanged(nameof(IsActiveToday));
            }
        }
    }

    public DateTime? DueDate
    {
        get => _dueDate;
        set
        {
            if (SetField(ref _dueDate, value))
            {
                OnPropertyChanged(nameof(DateRangeText));
                OnPropertyChanged(nameof(IsOverdue));
                OnPropertyChanged(nameof(IsDueToday));
            }
        }
    }

    void IJsonOnDeserializing.OnDeserializing() => _deserializing = true;
    void IJsonOnDeserialized.OnDeserialized() => _deserializing = false;

    public DateTime? ReminderAt
    {
        get => _reminderAt;
        set
        {
            if (SetField(ref _reminderAt, value))
            {
                if (!_deserializing)
                {
                    ReminderSent = false;
                }
                OnPropertyChanged(nameof(ReminderText));
            }
        }
    }

    public int Progress
    {
        get => _progress;
        set
        {
            var normalized = Math.Clamp(value, 0, 100);
            if (SetField(ref _progress, normalized))
            {
                OnPropertyChanged(nameof(ProgressText));
            }
        }
    }

    public int StepCurrent
    {
        get => _stepCurrent;
        set
        {
            var normalized = Math.Max(0, value);
            if (StepTotal > 0)
            {
                normalized = Math.Min(normalized, StepTotal);
            }
            if (SetField(ref _stepCurrent, normalized))
            {
                OnPropertyChanged(nameof(StepText));
                OnPropertyChanged(nameof(HasSteps));
            }
        }
    }

    public int StepTotal
    {
        get => _stepTotal;
        set
        {
            var normalized = Math.Clamp(value, 0, 99);
            if (SetField(ref _stepTotal, normalized))
            {
                if (StepCurrent > normalized)
                {
                    StepCurrent = normalized;
                }
                OnPropertyChanged(nameof(StepText));
                OnPropertyChanged(nameof(HasSteps));
            }
        }
    }

    public TodoStatus Status
    {
        get => _status;
        set
        {
            if (SetField(ref _status, value))
            {
                if (value == TodoStatus.Completed && Progress != 100)
                {
                    Progress = 100;
                }

                if (value == TodoStatus.Completed && StepTotal > 0 && StepCurrent != StepTotal)
                {
                    StepCurrent = StepTotal;
                }

                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(IsCompleted));
                OnPropertyChanged(nameof(IsOverdue));
            }
        }
    }

    public TodoPriority Priority
    {
        get => _priority;
        set
        {
            if (SetField(ref _priority, value))
            {
                OnPropertyChanged(nameof(PriorityText));
            }
        }
    }

    public bool ShowOnWidget
    {
        get => _showOnWidget;
        set => SetField(ref _showOnWidget, value);
    }

    public bool ReminderSent
    {
        get => _reminderSent;
        set => SetField(ref _reminderSent, value);
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int TrackedSeconds
    {
        get => _trackedSeconds;
        set
        {
            var normalized = Math.Max(0, value);
            if (SetField(ref _trackedSeconds, normalized))
            {
                OnPropertyChanged(nameof(TrackedTimeText));
            }
        }
    }

    [JsonIgnore]
    public string TrackedTimeText => Services.FocusDuration.FormatCompact(_trackedSeconds);

    public DateTime CreatedAt
    {
        get => _createdAt;
        set => SetField(ref _createdAt, value);
    }

    public DateTime UpdatedAt
    {
        get => _updatedAt;
        set => SetField(ref _updatedAt, value);
    }

    [JsonIgnore]
    public bool IsCompleted => Status == TodoStatus.Completed;

    [JsonIgnore]
    public bool IsOverdue => !IsDeleted && !IsCompleted && DueDate.HasValue && DueDate.Value.Date < DateTime.Today;

    [JsonIgnore]
    public bool IsDueToday => !IsDeleted && !IsCompleted && DueDate.HasValue && DueDate.Value.Date == DateTime.Today;

    [JsonIgnore]
    public bool IsActiveToday => !IsDeleted && !IsCompleted
                                 && (!StartDate.HasValue || StartDate.Value.Date <= DateTime.Today)
                                 && (!DueDate.HasValue || DueDate.Value.Date >= DateTime.Today);

    [JsonIgnore]
    public string ProgressText => $"{Progress}%";

    [JsonIgnore]
    public bool HasSteps => StepTotal > 0;

    [JsonIgnore]
    public string StepText => HasSteps ? $"{StepCurrent} / {StepTotal}" : string.Empty;

    [JsonIgnore]
    public string StatusText => Status switch
    {
        TodoStatus.NotStarted => "未开始",
        TodoStatus.InProgress => "进行中",
        TodoStatus.Completed => "已完成",
        TodoStatus.Blocked => "受阻",
        _ => "未知"
    };

    [JsonIgnore]
    public string PriorityText => Priority switch
    {
        TodoPriority.Low => "低",
        TodoPriority.Normal => "普通",
        TodoPriority.High => "高",
        TodoPriority.Urgent => "紧急",
        _ => "普通"
    };

    [JsonIgnore]
    public string DateRangeText
    {
        get
        {
            var start = StartDate?.ToString("yyyy/M/d") ?? "未设开始";
            var due = DueDate?.ToString("yyyy/M/d") ?? "未设截止";
            return $"{start}  →  {due}";
        }
    }

    [JsonIgnore]
    public string ReminderText => ReminderAt?.ToString("yyyy/M/d HH:mm") ?? "未设提醒";

    public TodoTask Clone()
    {
        return new TodoTask
        {
            Id = Id,
            CompletedAt = CompletedAt, DeletedAt = DeletedAt, Repeat = Repeat, NextOccurrenceId = NextOccurrenceId, RepeatAnchorDay = RepeatAnchorDay, RepeatAnchorMonth = RepeatAnchorMonth,
            Checklist = Checklist.Select(item => item.Clone()).ToList(),
            NeedsTriage = NeedsTriage, Plan = Plan, SourceTarget = SourceTarget,
            BeforeCompletion = BeforeCompletion is null ? null : new CompletionSnapshot { Status=BeforeCompletion.Status, Progress=BeforeCompletion.Progress, StepCurrent=BeforeCompletion.StepCurrent, StepTotal=BeforeCompletion.StepTotal, CompletedChecklistIds = [.. BeforeCompletion.CompletedChecklistIds] },
            Title = Title,
            Project = Project,
            Category = Category,
            Notes = Notes,
            StartDate = StartDate,
            DueDate = DueDate,
            ReminderAt = ReminderAt,
            Progress = Progress,
            StepCurrent = StepCurrent,
            StepTotal = StepTotal,
            Status = Status,
            Priority = Priority,
            ShowOnWidget = ShowOnWidget,
            ReminderSent = ReminderSent,
            TrackedSeconds = TrackedSeconds,
            CreatedAt = CreatedAt,
            UpdatedAt = UpdatedAt
        };
    }

    public void CopyFrom(TodoTask other)
    {
        CompletedAt = other.CompletedAt; DeletedAt = other.DeletedAt; Repeat = other.Repeat; NextOccurrenceId = other.NextOccurrenceId; RepeatAnchorDay = other.RepeatAnchorDay; RepeatAnchorMonth = other.RepeatAnchorMonth;
        Checklist = other.Checklist.Select(item => item.Clone()).ToList();
        NeedsTriage = other.NeedsTriage;
        Plan = other.Plan;
        SourceTarget = other.SourceTarget;
        BeforeCompletion = other.BeforeCompletion;
        Title = other.Title;
        Project = other.Project;
        Category = other.Category;
        Notes = other.Notes;
        StartDate = other.StartDate;
        DueDate = other.DueDate;
        ReminderAt = other.ReminderAt;
        Progress = other.Progress;
        StepTotal = other.StepTotal;
        StepCurrent = other.StepCurrent;
        Status = other.Status;
        Priority = other.Priority;
        ShowOnWidget = other.ShowOnWidget;
        ReminderSent = other.ReminderSent;
        TrackedSeconds = Math.Max(TrackedSeconds, other.TrackedSeconds);
        UpdatedAt = DateTime.Now;
    }

    public bool TryApplyEdit(
        string title,
        string currentStepText,
        string totalStepText,
        DateTime? startDate,
        DateTime? dueDate,
        TodoStatus requestedStatus,
        int progress,
        bool completionRequested,
        out (string PropertyName, string Message) error)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            error = (nameof(Title), "请填写待办名称。");
            return false;
        }

        startDate = startDate?.Date;
        dueDate = dueDate?.Date;
        if (startDate.HasValue && dueDate.HasValue && dueDate.Value < startDate.Value)
        {
            error = (nameof(DueDate), "结束日期不能早于开始日期。");
            return false;
        }

        if (!int.TryParse(totalStepText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stepTotal)
            || !int.TryParse(currentStepText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stepCurrent)
            || stepTotal is < 0 or > 99 || stepCurrent < 0 || stepCurrent > stepTotal)
        {
            error = (nameof(StepTotal), "步骤请填写 0 到 99 的整数，当前步骤不能大于总步骤。");
            return false;
        }

        if ((requestedStatus == TodoStatus.Completed || stepTotal > 0 && stepCurrent == stepTotal) && Status != TodoStatus.Completed) RememberCompletionState();
        if (Checklist.Count > 0)
        {
            if (completionRequested && requestedStatus == TodoStatus.Completed) foreach (var item in Checklist) item.Done = true;
            else if (IsCompleted && requestedStatus != TodoStatus.Completed)
                foreach (var item in Checklist) item.Done = BeforeCompletion?.CompletedChecklistIds.Contains(item.Id) == true;
        }
        var dueDateChanged = DueDate != dueDate;
        Title = title.Trim();
        StartDate = startDate;
        DueDate = dueDate;
        // Editing the due date of a monthly repeat re-anchors the schedule to the new day;
        // otherwise the old anchor would keep firing on a day the user replaced.
        if (dueDateChanged && Repeat is RepeatRule.Monthly or RepeatRule.Yearly)
        {
            RepeatAnchorDay = dueDate?.Day ?? 0;
            RepeatAnchorMonth = Repeat == RepeatRule.Yearly ? dueDate?.Month ?? 0 : 0;
        }
        Status = requestedStatus;
        StepTotal = stepTotal;
        // A new Completed selection wins; an unchanged Completed status lets reduced steps reopen.
        StepCurrent = completionRequested && requestedStatus == TodoStatus.Completed ? stepTotal : stepCurrent;
        Progress = progress;
        Normalize();
        if (Status == TodoStatus.NotStarted && Progress > 0)
        {
            Status = TodoStatus.InProgress;
        }

        error = (string.Empty, string.Empty);
        return true;
    }

    public void SyncRepeatAnchor()
    {
        if (Repeat == RepeatRule.Monthly)
        {
            RepeatAnchorDay = DueDate?.Day ?? 0;
            RepeatAnchorMonth = 0;
        }
        else if (Repeat == RepeatRule.Yearly)
        {
            RepeatAnchorDay = DueDate?.Day ?? 0;
            RepeatAnchorMonth = DueDate?.Month ?? 0;
        }
        else
        {
            RepeatAnchorDay = 0;
            RepeatAnchorMonth = 0;
        }
    }

    public void Normalize()
    {
        Checklist ??= [];
        if (Plan is { } plan)
        {
            if (plan.Date.TimeOfDay != TimeSpan.Zero) plan = plan with { Date = plan.Date.Date };
            if (plan.StartMinute is { } minute && !DayPlan.IsValidSlot(minute, plan.Minutes))
                plan = plan with { StartMinute = null, Minutes = 30 };
            Plan = plan;
            NeedsTriage = false;
        }
        if (BeforeCompletion is { } previous) previous.CompletedChecklistIds ??= [];
        if (Checklist.Any(item => item is null)) throw new JsonException("子任务中包含无效项目。");
        if (Checklist.Count > 99) throw new JsonException("子任务不能超过 99 项。");
        foreach (var item in Checklist) item.Title = (item.Title ?? string.Empty).Trim();
        if (Checklist.Count > 0)
        {
            StepTotal = Checklist.Count;
            StepCurrent = Checklist.Count(item => item.Done);
        }
        Title = Title.Trim();
        Project = Project.Trim();
        Category = Category.Trim();
        if (NeedsTriage && (StartDate.HasValue || DueDate.HasValue || ReminderAt.HasValue ||
            Project.Length > 0 || Category.Length > 0 || Priority != TodoPriority.Normal))
            NeedsTriage = false;
        Progress = Math.Clamp(Progress, 0, 100);
        StepTotal = Math.Clamp(StepTotal, 0, 99);
        StepCurrent = StepTotal == 0 ? 0 : Math.Clamp(StepCurrent, 0, StepTotal);
        RepeatAnchorDay = Math.Clamp(RepeatAnchorDay, 0, 31);
        RepeatAnchorMonth = Math.Clamp(RepeatAnchorMonth, 0, 12);
        TrackedSeconds = Math.Max(0, TrackedSeconds);
        if (StepTotal > 0)
        {
            Progress = (int)Math.Round(StepCurrent * 100.0 / StepTotal);
            if (StepCurrent == StepTotal)
            {
                Status = TodoStatus.Completed;
            }
            else
            {
                if (Status == TodoStatus.Completed)
                {
                    Status = TodoStatus.InProgress;
                }
            }
        }
        else if (Status == TodoStatus.Completed)
        {
            Progress = 100;
        }

        if (StartDate.HasValue)
        {
            StartDate = StartDate.Value.Date;
        }

        if (DueDate.HasValue)
        {
            DueDate = DueDate.Value.Date;
        }
        if (IsCompleted) CompletedAt ??= UpdatedAt;
        else CompletedAt = null;
    }
}

public enum RepeatRule { None, Daily, Weekdays, Weekly, Monthly, Biweekly, Yearly }

public sealed record DayPlan(DateTime Date, int Order, int? StartMinute = null, int Minutes = 30)
{
    public static bool IsValidSlot(int minute, int duration) =>
        duration is 30 or 60 && minute >= 0 && minute % 30 == 0 && minute <= 1440 - duration;

    public static string Clock(int minute) => $"{minute / 60:00}:{minute % 60:00}";
    [JsonIgnore] public string TimeLabel => StartMinute is { } start ? $"{Clock(start)}–{Clock(start + Minutes)}" : "未分配时段";
}

public static class RepeatRules
{
    public static IReadOnlyList<(RepeatRule Rule, string Label)> Choices { get; } =
    [
        (RepeatRule.None, "不重复"),
        (RepeatRule.Daily, "每天"),
        (RepeatRule.Weekdays, "工作日"),
        (RepeatRule.Weekly, "每周"),
        (RepeatRule.Biweekly, "每两周"),
        (RepeatRule.Monthly, "每月"),
        (RepeatRule.Yearly, "每年")
    ];

    public static string Label(RepeatRule rule)
    {
        foreach (var choice in Choices)
        {
            if (choice.Rule == rule)
            {
                return choice.Label;
            }
        }

        return rule.ToString();
    }
}

public sealed class ChecklistItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public bool Done { get; set; }
    public ChecklistItem Clone() => new() { Id = Id, Title = Title, Done = Done };
}
