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
    public int? RelativeDays { get; set; } = 0;
    public bool Custom { get; set; }
    public DateTime? Date { get; set; }
    public string DateText { get; set; } = "";
    public bool InvalidDate { get; set; }
}
public sealed class InlineTaskDraft
{
    public DateTime OriginalUpdatedAt { get; set; }
    public string[] Text { get; set; } = [];
    public string[] Dates { get; set; } = [];
    public int[] Choices { get; set; } = [];
    public double Progress { get; set; }
    public bool ShowOnWidget { get; set; }
}
