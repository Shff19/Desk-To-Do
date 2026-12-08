using System.Collections.ObjectModel;

namespace DeskTodoWidget.Models;

/// <summary>
/// Existing todos, notes, shortcuts, reminders and drafts. They stay a side slot
/// and are never promoted into jobs.
/// </summary>
public sealed class PersonalSlot
{
    public Dictionary<Guid, DateTime> DueReminderDeliveries { get; set; } = [];
    public List<Guid> ReminderInbox { get; set; } = [];
    public QuickTaskDraft QuickDraft { get; set; } = new();
    public Dictionary<Guid, InlineTaskDraft> InlineDrafts { get; set; } = [];
    public List<TaskActivity> TaskActivities { get; set; } = [];
    public ObservableCollection<TodoTask> Tasks { get; set; } = [];
    public ObservableCollection<QuickShortcut> Shortcuts { get; set; } = [];
    public ObservableCollection<StickyNote> Notes { get; set; } = [];
}
