using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

public static class TaskQueryService
{
    public static bool IsToday(TodoTask task, DateTime today) => !task.IsDeleted &&
        (task.DueDate?.Date == today.Date || task.StartDate?.Date == today.Date || task.ReminderAt?.Date == today.Date
         || task.CompletedAt?.Date == today.Date || (!task.IsCompleted && task.DueDate?.Date < today.Date));

    public static IEnumerable<TodoTask> Filter(IEnumerable<TodoTask> tasks, string view, DateTime today, bool widget = false)
    {
        var query = view == "recycle" ? tasks.Where(t => t.IsDeleted) : tasks.Where(t => !t.IsDeleted);
        if (widget) query = query.Where(t => !t.IsCompleted && t.ShowOnWidget);
        return view switch
        {
            "inbox" => query.Where(t => !t.IsCompleted && t.NeedsTriage),
            "myday" => query.Where(t => !t.IsCompleted && t.Plan?.Date == today.Date),
            "today" => query.Where(t => IsToday(t, today)),
            "week" or "upcoming" => query.Where(t => !t.IsCompleted && t.DueDate?.Date <= today.Date.AddDays(6)),
            "overdue" => query.Where(t => !t.IsCompleted && t.DueDate?.Date < today.Date),
            "undated" => query.Where(t => !t.IsCompleted && !t.DueDate.HasValue),
            "completed" => query.Where(t => t.IsCompleted),
            "recycle" => query,
            _ => query.Where(t => !t.IsCompleted)
        };
    }

    public static IOrderedEnumerable<TodoTask> Sort(IEnumerable<TodoTask> tasks, string sort) => sort switch
    {
        "plan" => tasks.OrderBy(t => t.Plan?.Order ?? int.MaxValue).ThenBy(t => t.CreatedAt).ThenBy(t => t.Id),
        "priority" => tasks.OrderByDescending(t => t.Priority).ThenBy(t => t.DueDate ?? DateTime.MaxValue),
        "due" => tasks.OrderBy(t => t.DueDate ?? DateTime.MaxValue).ThenByDescending(t => t.Priority),
        "progress" => tasks.OrderByDescending(t => t.Progress).ThenBy(t => t.DueDate ?? DateTime.MaxValue),
        "updated" => tasks.OrderByDescending(t => t.UpdatedAt),
        "title" => tasks.OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase),
        _ => tasks.OrderBy(t => t.IsOverdue ? 0 : t.IsDueToday ? 1 : 2).ThenByDescending(t => t.Priority)
            .ThenBy(t => t.DueDate ?? DateTime.MaxValue).ThenByDescending(t => t.UpdatedAt)
    };

    public static bool IsDaySuggestion(TodoTask task, DateTime day)
    {
        if (task.IsDeleted || task.IsCompleted || task.Plan?.Date >= day.Date) return false;
        return task.Plan is not null || task.StartDate?.Date <= day.Date || task.Status == TodoStatus.InProgress
            || task.ReminderAt?.Date == day.Date || (task.DueDate?.Date - day.Date)?.TotalDays <= 6;
    }

    public static bool MatchesProject(TodoTask task, string? project)
        => string.IsNullOrWhiteSpace(project)
           || string.Equals(task.Project.Trim(), project.Trim(), StringComparison.CurrentCultureIgnoreCase);

    public static bool MatchesQuery(TodoTask task, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        if (task.Title.Contains(query, comparison) || task.Project.Contains(query, comparison)
            || task.Category.Contains(query, comparison) || task.Notes.Contains(query, comparison)) return true;
        foreach (var item in task.Checklist)
            if (item.Title.Contains(query, comparison)) return true;
        return false;
    }
}
