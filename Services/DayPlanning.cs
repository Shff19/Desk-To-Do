using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    internal void FinishTriage(TodoTask task)
    {
        if (!task.NeedsTriage || task.IsDeleted || task.IsCompleted || !State.Tasks.Contains(task)) return;
        task.NeedsTriage = false;
        task.UpdatedAt = DateTime.Now;
        RecordActivity(task, "已整理");
        SaveAndRefresh();
    }

    internal void PlanForDay(TodoTask task, DateTime day)
        => SetDayPlan(task, day, task.Plan?.StartMinute, task.Plan?.Minutes ?? 30);

    internal bool SetDayPlan(TodoTask task, DateTime day, int? startMinute, int minutes)
    {
        if (task.IsDeleted || task.IsCompleted || !State.Tasks.Contains(task)) return false;
        day = day.Date;
        if (startMinute is { } start)
        {
            if (!DayPlan.IsValidSlot(start, minutes))
            {
                Announce("请选择当天内的半小时起点和 30 / 60 分钟时长。");
                return false;
            }
            var conflict = State.Tasks.FirstOrDefault(other => other != task && !other.IsDeleted && !other.IsCompleted
                && other.Plan is { StartMinute: { } otherStart } p && p.Date == day
                && otherStart < start + minutes && start < otherStart + p.Minutes);
            if (conflict is not null)
            {
                Announce($"时段与「{conflict.Title}」重叠，请另选时间。");
                return false;
            }
        }
        var current = task.Plan;
        if (current?.Date == day && current.StartMinute == startMinute && (startMinute is null || current.Minutes == minutes)) return true;
        var order = current?.Date == day ? current.Order : NextPlanOrder(day);
        task.Plan = new(day, order, startMinute, startMinute.HasValue ? minutes : 30);
        task.NeedsTriage = false;
        task.UpdatedAt = DateTime.Now;
        RecordActivity(task, "安排工作", $"{day:yyyy/M/d} · {task.Plan.TimeLabel}");
        Notice = $"已安排 {day:M/d} · {task.Plan.TimeLabel}：{task.Title}";
        NoticeTaskId = task.Id;
        SaveAndRefresh();
        return true;
    }

    internal void ClearDayPlan(TodoTask task)
    {
        if (task.Plan is null || task.IsDeleted || task.IsCompleted || !State.Tasks.Contains(task)) return;
        task.Plan = null;
        task.UpdatedAt = DateTime.Now;
        RecordActivity(task, "移出工作计划");
        SaveAndRefresh();
    }

    private List<TodoTask> OrderedPlan(DateTime day) => TaskQueryService.Sort(
        TaskQueryService.Filter(State.Tasks, "myday", day), "plan").ToList();

    private int NextPlanOrder(DateTime day)
    {
        var ordered = OrderedPlan(day);
        if (ordered.Count == 0) return 0;
        var last = ordered[^1].Plan!.Order;
        if (last < int.MaxValue) return last + 1;
        WritePlanOrder(ordered);
        return ordered.Count;
    }

    private static void WritePlanOrder(List<TodoTask> ordered)
    {
        for (var i = 0; i < ordered.Count; i++)
        {
            var task = ordered[i];
            if (task.Plan is { } plan && plan.Order != i)
            {
                task.Plan = plan with { Order = i };
                task.UpdatedAt = DateTime.Now;
            }
        }
    }

    internal void MoveInDayPlan(TodoTask task, int direction)
    {
        if (task.Plan is not { } plan) return;
        var ordered = OrderedPlan(plan.Date);
        var from = ordered.IndexOf(task);
        var to = from + Math.Sign(direction);
        if (from < 0 || to < 0 || to >= ordered.Count || from == to) return;
        ordered.RemoveAt(from);
        ordered.Insert(to, task);
        WritePlanOrder(ordered);
        SaveAndRefresh();
    }
}
