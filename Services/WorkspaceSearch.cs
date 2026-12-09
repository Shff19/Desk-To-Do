using System.Windows;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal sealed record WorkspaceHit(string Group, string Label, string Keywords, Action Open)
{
    internal bool Matches(string query) => Label.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Keywords.Contains(query, StringComparison.CurrentCultureIgnoreCase);
}

public sealed partial class AppRuntime
{
    internal void ShowWorkspaceSearch(Window owner)
    {
        var dialog = new WorkspaceSearchWindow(BuildSearchEntries()) { Owner = owner };
        if (dialog.ShowDialog() == true) dialog.Selection?.Open();
    }

    internal List<WorkspaceHit> BuildSearchEntries()
    {
        var entries = new List<WorkspaceHit>
        {
            new("操作", "打开我的今天", "个人计划", () => WidgetWindow?.ShowPersonalView("myday")),
            new("操作", "打开个人待整理", "收件箱", () => WidgetWindow?.ShowPersonalView("inbox")),
            new("操作", "安排今天的工作时段", "日历 排程", () => WidgetWindow?.ShowDaySchedule())
        };
        foreach (var task in State.Tasks.Where(t => !t.IsDeleted).OrderBy(t => t.IsCompleted).ThenByDescending(t => t.UpdatedAt))
        {
            entries.Add(new("待办", task.Title + (task.IsCompleted ? " · 已完成" : ""),
                string.Join('\n', task.Project, task.Category, task.Notes, task.SourceTarget),
                () => OpenSearchTask(task.Id, null)));
            foreach (var step in task.Checklist)
                entries.Add(new("子任务", $"{step.Title} · {task.Title}" + (step.Done ? " · 已完成" : ""),
                    task.Project, () => OpenSearchTask(task.Id, step.Id)));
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
        return entries;
    }

    private void OpenSearchTask(Guid taskId, Guid? stepId)
    {
        var task = State.Tasks.FirstOrDefault(t => t.Id == taskId && !t.IsDeleted);
        if (task is null) return;
        ShowTaskDetails(task);
        if (stepId is { } id) _detailWindows[taskId].RevealStep(id);
    }
}
