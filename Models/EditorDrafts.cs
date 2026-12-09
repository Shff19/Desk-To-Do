namespace DeskTodoWidget.Models;

public sealed class CompletionSnapshot
{
    public List<Guid> CompletedChecklistIds { get; set; } = [];
    public TodoStatus Status { get; set; }
    public int Progress { get; set; }
    public int StepCurrent { get; set; }
    public int StepTotal { get; set; }
}
public sealed class QuickTaskDraft
{
    public string Title { get; set; } = "";
    public string Project { get; set; } = "";
    public int? RelativeDays { get; set; }
    public bool Custom { get; set; }
    public DateTime? Date { get; set; }
    public string DateText { get; set; } = "";
    public bool InvalidDate { get; set; }
    public QuickField LiteralFields { get; set; }
    public string SourceTarget { get; set; } = "";
}

[Flags]
public enum QuickField { None = 0, Deadline = 1, Reminder = 2, Project = 4, Priority = 8 }
public sealed class InlineTaskDraft
{
    public DateTime OriginalUpdatedAt { get; set; }
    public string[] Text { get; set; } = [];
    public string[] Dates { get; set; } = [];
    public int[] Choices { get; set; } = [];
    public double Progress { get; set; }
    public bool ShowOnWidget { get; set; }
}
