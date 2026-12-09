using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using DeskTodoWidget.JobKernel;

namespace DeskTodoWidget.Models;

public sealed class AppState
{
    public int SchemaVersion { get; set; } = JobSchema.Current;
    public List<Job> Jobs { get; set; } = [];
    public List<JobEvent> Events { get; set; } = [];
    public List<IntakeItem> Intake { get; set; } = [];
    public PersonalSlot Personal { get; set; } = new();
    public WidgetSettings Settings { get; set; } = new();

    [JsonIgnore]
    public Dictionary<Guid, DateTime> DueReminderDeliveries
    {
        get => Personal.DueReminderDeliveries ??= [];
        set => Personal.DueReminderDeliveries = value ?? [];
    }

    [JsonIgnore]
    public List<Guid> ReminderInbox
    {
        get => Personal.ReminderInbox ??= [];
        set => Personal.ReminderInbox = value ?? [];
    }

    [JsonIgnore]
    public QuickTaskDraft QuickDraft
    {
        get => Personal.QuickDraft ??= new();
        set => Personal.QuickDraft = value ?? new();
    }

    [JsonIgnore]
    public Dictionary<Guid, InlineTaskDraft> InlineDrafts
    {
        get => Personal.InlineDrafts ??= [];
        set => Personal.InlineDrafts = value ?? [];
    }

    [JsonIgnore]
    public List<TaskActivity> TaskActivities
    {
        get => Personal.TaskActivities ??= [];
        set => Personal.TaskActivities = value ?? [];
    }

    [JsonIgnore]
    public ObservableCollection<TodoTask> Tasks
    {
        get => Personal.Tasks ??= [];
        set => Personal.Tasks = value ?? [];
    }

    [JsonIgnore]
    public ObservableCollection<QuickShortcut> Shortcuts
    {
        get => Personal.Shortcuts ??= [];
        set => Personal.Shortcuts = value ?? [];
    }

    [JsonIgnore]
    public ObservableCollection<StickyNote> Notes
    {
        get => Personal.Notes ??= [];
        set => Personal.Notes = value ?? [];
    }

    public void Normalize()
    {
        if (SchemaVersion > JobSchema.Current) throw new InvalidDataException(JobSchema.FutureMessage);
        Personal ??= new();
        Jobs ??= [];
        Events ??= [];
        Intake ??= [];
        JobWorkflow.Normalize(Jobs, Events, Intake);
        SchemaVersion = JobSchema.Current;
        TaskActivities ??= [];
        TaskActivities = TaskActivities.Where(item => item is not null).OrderByDescending(item => item.Timestamp).Take(2000).ToList();
        Tasks ??= [];
        ReminderInbox ??= [];
        Shortcuts ??= [];
        Notes ??= [];
        Settings ??= new WidgetSettings();
        DueReminderDeliveries ??= [];
        var taskIds = Tasks.Select(task => task.Id).ToHashSet();
        foreach (var id in DueReminderDeliveries.Keys.Where(id => !taskIds.Contains(id)).ToArray()) DueReminderDeliveries.Remove(id);
        Settings.Reminders ??= new(); Settings.Reminders.Normalize();
        QuickDraft ??= new(); InlineDrafts ??= [];
        QuickDraft.Title ??= ""; QuickDraft.Project ??= ""; QuickDraft.DateText ??= "";
        QuickDraft.SourceTarget ??= "";
        if (QuickDraft.RelativeDays is not (null or 0 or 1)) QuickDraft.RelativeDays = null;
        foreach (var id in InlineDrafts.Keys.Where(id => !taskIds.Contains(id) || InlineDrafts[id] is null).ToArray()) InlineDrafts.Remove(id);
        foreach (var draft in InlineDrafts.Values)
        {
            draft.Text ??= []; draft.Dates ??= []; draft.Choices ??= [];
            for (var i = 0; i < draft.Text.Length; i++) draft.Text[i] ??= "";
            for (var i = 0; i < draft.Dates.Length; i++) draft.Dates[i] ??= "";
            draft.Progress = double.IsFinite(draft.Progress) ? Math.Clamp(draft.Progress, 0, 100) : 0;
        }
        Settings.FavoriteShortcutIds ??= [];

        foreach (var task in Tasks)
        {
            task.Normalize();
        }
        // Checklist normalization may complete a task; reconcile reminders only
        // after that, so repeated save/import normalization is idempotent.
        var activeTaskIds = Tasks.Where(t => !t.IsDeleted && !t.IsCompleted).Select(t => t.Id).ToHashSet();
        ReminderInbox = ReminderInbox.Where(activeTaskIds.Contains).Distinct().ToList();

        foreach (var shortcut in Shortcuts)
        {
            shortcut.Name = shortcut.Name.Trim();
            shortcut.Target = shortcut.Target.Trim();
        }

        var shortcutIds = Shortcuts.Select(item => item.Id).ToHashSet();
        Settings.FavoriteShortcutIds = Settings.FavoriteShortcutIds
            .Where(shortcutIds.Contains)
            .Distinct()
            .ToList();
    }
}

public sealed class WidgetSettings : ObservableObject
{
    private double _widgetWidth = 420;
    private double _widgetHeight;
    public double WidgetWidth { get => _widgetWidth; set => _widgetWidth = double.IsFinite(value) ? Math.Clamp(value, 380, 2400) : 420; }
    // Zero preserves the original content-driven height until the first manual resize.
    public double WidgetHeight { get => _widgetHeight; set => _widgetHeight = double.IsFinite(value) && value > 0 ? Math.Clamp(value, 240, 2000) : 0; }
    public ReminderPreferences Reminders { get; set; } = new();
    public bool KeepToolbarReadable { get; set; } = true;
    public bool CalendarModeEnabled { get; set; }
    public string CalendarViewMode { get; set; } = "Day";
    public string MenuTextColor { get; set; } = "#24344B";
    public string MenuFontFamily { get; set; } = DeskTodoWidget.Services.TypographySettings.DefaultFontFamily;
    public double MenuFontSize { get; set; } = 12;
    public bool MenuBold { get; set; }
    public bool MenuItalic { get; set; }
    public string TaskFontFamily { get; set; } = DeskTodoWidget.Services.TypographySettings.DefaultFontFamily;
    public double TaskFontSize { get; set; } = 14;
    public bool TaskBold { get; set; } = true;
    public bool TaskItalic { get; set; }

    private bool _widgetVisible = true;
    private bool _widgetLocked;
    private bool _widgetAlwaysOnTop = true;
    private bool _startWithWindows;
    private double _widgetLeft = 72;
    private double _widgetTop = 120;
    private int _widgetOpacityPercent = 100;
    private int _backgroundOpacityPercent = 96;
    private int _contentOpacityPercent = 100;
    private int _textOpacityPercent = 100;
    private string _widgetTheme = "ink";
    private string _widgetTextColor = "ice";
    private string _widgetCustomTextColor = "#F2F7F7";
    private bool _widgetSummaryVisible = true;
    private string _widgetView = "all";
    private string _taskSort = "smart";

    public bool WidgetVisible
    {
        get => _widgetVisible;
        set => SetField(ref _widgetVisible, value);
    }

    public bool WidgetLocked
    {
        get => _widgetLocked;
        set => SetField(ref _widgetLocked, value);
    }

    public bool WidgetAlwaysOnTop
    {
        get => _widgetAlwaysOnTop;
        set => SetField(ref _widgetAlwaysOnTop, value);
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set => SetField(ref _startWithWindows, value);
    }

    public double WidgetLeft
    {
        get => _widgetLeft;
        set => SetField(ref _widgetLeft, double.IsFinite(value) ? value : 72);
    }

    public double WidgetTop
    {
        get => _widgetTop;
        set => SetField(ref _widgetTop, double.IsFinite(value) ? value : 120);
    }

    public int WidgetOpacityPercent
    {
        get => _widgetOpacityPercent;
        set => SetField(ref _widgetOpacityPercent, Math.Clamp(value, 45, 100));
    }

    public int BackgroundOpacityPercent
    {
        get => _backgroundOpacityPercent;
        set => SetField(ref _backgroundOpacityPercent, Math.Clamp(value, 0, 100));
    }

    public int ContentOpacityPercent
    {
        get => _contentOpacityPercent;
        set => SetField(ref _contentOpacityPercent, Math.Clamp(value, 0, 100));
    }

    public int TextOpacityPercent
    {
        get => _textOpacityPercent;
        set => SetField(ref _textOpacityPercent, Math.Clamp(value, 20, 100));
    }

    public string WidgetTheme
    {
        get => _widgetTheme;
        set => SetField(ref _widgetTheme, string.IsNullOrWhiteSpace(value) ? "ink" : value);
    }

    public string WidgetTextColor
    {
        get => _widgetTextColor;
        set => SetField(ref _widgetTextColor, string.IsNullOrWhiteSpace(value) ? "ice" : value);
    }

    public string WidgetCustomTextColor
    {
        get => _widgetCustomTextColor;
        set => SetField(ref _widgetCustomTextColor, string.IsNullOrWhiteSpace(value) ? "#F2F7F7" : value.Trim());
    }

    public bool WidgetSummaryVisible
    {
        get => _widgetSummaryVisible;
        set => SetField(ref _widgetSummaryVisible, value);
    }

    public string WidgetView
    {
        get => _widgetView;
        set => SetField(ref _widgetView, string.IsNullOrWhiteSpace(value) ? "all" : value);
    }

    public string TaskSort
    {
        get => _taskSort;
        set => SetField(ref _taskSort, string.IsNullOrWhiteSpace(value) ? "smart" : value);
    }

    private string _widgetProjectFilter = string.Empty;
    private string _workspaceMode = "auto";
    private string _quickCaptureHotkey = "Ctrl+Alt+N";

    public string WidgetProjectFilter
    {
        get => _widgetProjectFilter ?? string.Empty;
        set => SetField(ref _widgetProjectFilter, value?.Trim() ?? string.Empty);
    }

    public string WorkspaceMode
    {
        get => _workspaceMode;
        set => SetField(ref _workspaceMode, value is "personal" or "jobs" ? value : "auto");
    }

    public string QuickCaptureHotkey
    {
        get => _quickCaptureHotkey;
        set => SetField(ref _quickCaptureHotkey, string.IsNullOrWhiteSpace(value) ? "Ctrl+Alt+N" : value.Trim());
    }

    public List<Guid> FavoriteShortcutIds { get; set; } = [];
    public bool ShortcutsInitialized { get; set; }
}
