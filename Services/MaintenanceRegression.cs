using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

internal static class MaintenanceRegression
{
    internal static void Run(string directory)
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Maintenance regression: " + message);
        }

        // Older backups can contain completed checklists without the completion snapshot.
        var store = new AppDataStore(Path.Combine(directory, "legacy-checklist.json"));
        using var runtime = new AppRuntime(store, false);
        var task = new TodoTask { Title = "旧版已完成事项", Status = TodoStatus.Completed,
            Checklist = [new() { Title = "第一步", Done = true }, new() { Title = "第二步", Done = true }] };
        runtime.State.Tasks.Add(task); runtime.PersistState();
        runtime.ToggleTaskCompleted(task, false);
        Check(!task.IsCompleted && task.StepCurrent == 1 && task.Progress == 50 && !task.Checklist[^1].Done,
            "Reopening a legacy checklist must stay reopened after automatic normalization.");
        Check(!store.Load().Tasks.Single().IsCompleted, "Reopened legacy checklists must survive restarting.");

        foreach (var repeat in new[] { RepeatRule.Daily, RepeatRule.Weekdays, RepeatRule.Weekly, RepeatRule.Biweekly, RepeatRule.Monthly, RepeatRule.Yearly })
        {
            var boundary = new TodoTask { Title = "极限日期重复事项", DueDate = DateTime.MaxValue.Date, Repeat = repeat };
            runtime.State.Tasks.Add(boundary);
            var count = runtime.State.Tasks.Count;
            runtime.ToggleTaskCompleted(boundary, true);
            Check(boundary.IsCompleted && boundary.NextOccurrenceId is null && runtime.State.Tasks.Count == count,
                "Completing a recurring task at the calendar boundary must persist without creating an invalid next task.");
        }

        // A missing optional field in a backup must not break the editor after a successful import.
        var backup = Path.Combine(directory, "optional-fields.json");
        runtime.State.QuickDraft.Title = null!;
        runtime.State.QuickDraft.DateText = null!;
        runtime.State.InlineDrafts[task.Id] = new() { Text = null!, Dates = null!, Choices = null! };
        task.BeforeCompletion = new() { CompletedChecklistIds = null! };
        AppDataStore.Export(runtime.State, backup);
        var imported = AppDataStore.ReadBackup(backup);
        Check(imported.QuickDraft.Title == "" && imported.QuickDraft.DateText == ""
            && imported.InlineDrafts[task.Id].Text.Length == 0 && imported.InlineDrafts[task.Id].Dates.Length == 0
            && imported.InlineDrafts[task.Id].Choices.Length == 0 && imported.Tasks[0].BeforeCompletion!.CompletedChecklistIds.Count == 0,
            "Missing optional draft/snapshot fields must be normalized before restoring editors.");
        runtime.State.InlineDrafts[task.Id] = null!;
        AppDataStore.Export(runtime.State, backup);
        Check(!AppDataStore.ReadBackup(backup).InlineDrafts.ContainsKey(task.Id), "Null draft entries must not make reopening the task crash.");

        // The source filename fits NTFS; the automatic backup filename does not.
        // This exercises a real I/O failure without changing directory permissions.
        var longPath = Path.Combine(directory, new string('p', 215) + ".json");
        const string partial = "{\"schemaVersion\":4,\"tasks\":[{\"title\":\"保留事项\"},null]}";
        File.WriteAllText(longPath, partial);
        var rejected = false;
        try { new AppDataStore(longPath).Load(); }
        catch (IOException) { rejected = true; }
        Check(rejected && File.ReadAllText(longPath) == partial,
            "Partial repair must stop if the exact source cannot be backed up.");

        // Schema 5 V3 collections (jobs / events / intake) must enforce the exact same backup-before-repair invariant.
        var v3RepairPath = Path.Combine(directory, "schema5-partial-jobs.json");
        const string v3Partial = "{\"schemaVersion\":5,\"jobs\":[{\"client\":\"保留客户\",\"languagePair\":\"en-US > zh-CN\"},null],\"events\":[null],\"intake\":[null],\"personal\":{\"tasks\":[]}}";
        File.WriteAllText(v3RepairPath, v3Partial);
        var v3Store = new AppDataStore(v3RepairPath);
        var v3Loaded = v3Store.Load();
        Check(v3Loaded.Jobs.Single().Client == "保留客户"
            && v3Store.LastLoadWarning is not null
            && v3Store.LastLoadWarning.Contains("损坏的作业单", StringComparison.Ordinal)
            && Directory.GetFiles(directory, "schema5-partial-jobs.json.unreadable-*.json").Length == 1,
            "Partial corruption in Schema 5 V3 collections must create an unreadable backup before dropping null items.");
    }
}
