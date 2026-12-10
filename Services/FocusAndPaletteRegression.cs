using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal static class FocusAndPaletteRegression
{
    internal static void Run(string directory)
    {
        CheckFocusDurationFormatting();
        CheckFocusLifecycleAndPersistence(directory);
        CheckFocusAndTaskRowCachingUi(directory);
        CheckPaletteMatchingAndPrefixes(directory);
    }

    private static void CheckFocusDurationFormatting()
    {
        Check(FocusDuration.FormatClock(0) == "00:00", "Zero seconds formats as 00:00.");
        Check(FocusDuration.FormatClock(125) == "02:05", "Minutes and seconds format with padding.");
        Check(FocusDuration.FormatClock(3661) == "1:01:01", "Hours display without dropping zero padding.");
        Check(FocusDuration.FormatCompact(0) == string.Empty, "Zero tracked time hides compact label.");
        Check(FocusDuration.FormatCompact(45) == "<1m", "Sub-minute tracked time renders as <1m.");
        Check(FocusDuration.FormatCompact(1500) == "25m", "Exact minutes format cleanly.");
        Check(FocusDuration.FormatCompact(4500) == "1h 15m", "Hours and minutes combine cleanly.");
    }

    private static void CheckFocusLifecycleAndPersistence(string directory)
    {
        var path = Path.Combine(directory, "focus.json");
        var clock = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);
        var store = new AppDataStore(path);
        using (var runtime = new AppRuntime(store, listenForActivation: false) { UtcNow = () => clock })
        {
            runtime.Initialize();
            var taskA = new TodoTask { Title = "月报整理", DueDate = new DateTime(2026, 1, 31), Repeat = RepeatRule.Monthly };
            var taskB = new TodoTask { Title = "接口联调" };
            runtime.State.Tasks.Add(taskA);
            runtime.State.Tasks.Add(taskB);
            runtime.SaveAndRefresh();

            // Countdown + pause + resume without double counting.
            runtime.StartFocus(taskA, 25);
            Check(runtime.IsFocusRunning && runtime.FocusedTaskId == taskA.Id && runtime.FocusIsCountdown && runtime.FocusTargetSeconds == 1500,
                "Starting 25m focus must activate countdown mode.");
            clock = clock.AddSeconds(90);
            Check(runtime.GetLiveTrackedSeconds(taskA) == 90 && runtime.FocusRemainingSeconds == 1410,
                "Live tracked and remaining seconds must follow wall-clock anchor.");
            runtime.ToggleFocusPause();
            Check(runtime.IsFocusPaused && taskA.TrackedSeconds == 90 && runtime.GetLiveTrackedSeconds(taskA) == 90,
                "Pausing must flush delta exactly once.");
            clock = clock.AddMinutes(10);
            Check(taskA.TrackedSeconds == 90 && runtime.GetLiveTrackedSeconds(taskA) == 90,
                "Elapsed wall time while paused must not accumulate.");
            runtime.ToggleFocusPause();
            clock = clock.AddSeconds(30);

            // CopyFrom with a stale clone must not erase newly accrued focus time.
            var staleClone = new TodoTask { Title = "月报整理（修订）", DueDate = taskA.DueDate, Repeat = taskA.Repeat, TrackedSeconds = 10 };
            taskA.CopyFrom(staleClone);
            Check(taskA.TrackedSeconds == 90, "Editing a task from a stale clone must preserve higher tracked seconds.");

            // Switching focus to task B must flush task A's remaining 30s (total 120s) and log activity.
            runtime.StartFocus(taskB, 15);
            Check(taskA.TrackedSeconds == 120 && runtime.FocusedTaskId == taskB.Id,
                "Switching tasks must flush prior task elapsed delta without double counting.");
            Check(runtime.State.TaskActivities.Any(a => a.TaskId == taskA.Id && a.Action == "专注记录"),
                "Sessions lasting at least one minute must write an activity record.");

            // Countdown overrun (e.g. laptop wake after 3 hours) caps cleanly at target duration (15m = 900s).
            clock = clock.AddHours(3);
            runtime.AdvanceFocusTick();
            Check(!runtime.IsFocusActive && taskB.TrackedSeconds == 900,
                "Completing an overrun countdown must cap accrued duration at target seconds.");
            Check(runtime.State.TaskActivities.Any(a => a.TaskId == taskB.Id && a.Action == "完成专注"),
                "Completing a countdown must record a completion activity entry.");

            // Stopwatch completion via CompleteFocusedTask flushes delta and zeroes recurring successor.
            runtime.StartFocus(taskA, null);
            Check(!runtime.FocusIsCountdown, "Null duration must start open stopwatch mode.");
            clock = clock.AddSeconds(60);
            runtime.CompleteFocusedTask();
            Check(!runtime.IsFocusActive && taskA.IsCompleted && taskA.TrackedSeconds == 180,
                "CompleteFocusedTask must flush active delta and complete the task.");
            var next = runtime.State.Tasks.Single(t => t.Id == taskA.NextOccurrenceId!.Value);
            Check(next.TrackedSeconds == 0, "Generated recurring occurrence must reset tracked seconds to zero.");
            Check(runtime.CanUndoCompletion, "Completion undo must remain intact when completing from focus bar.");

            // Reset clears active timer and tracked time cleanly.
            runtime.StartFocus(next, 25);
            clock = clock.AddSeconds(45);
            runtime.ResetTaskTrackedTime(next);
            Check(!runtime.IsFocusActive && next.TrackedSeconds == 0, "Resetting tracked time must clear active timer and counter.");

            // Active running segment flushes on TrySavePendingChanges / Dispose.
            runtime.StartFocus(next, null);
            clock = clock.AddSeconds(75);
            Check(runtime.TrySavePendingChanges(), "TrySavePendingChanges must succeed with active focus.");
            Check(next.TrackedSeconds == 75, "Pending focus elapsed seconds must flush before saving for shutdown.");
        }

        var reloaded = store.Load();
        Check(reloaded.SchemaVersion == 5, "TrackedSeconds must keep SchemaVersion at 5.");
        Check(reloaded.Tasks.Single(t => t.Title == "接口联调").TrackedSeconds == 900, "TrackedSeconds must survive reload.");
        var zeroTask = new TodoTask { Title = "零耗时" };
        reloaded.Tasks.Add(zeroTask);
        var rawJson = System.Text.Encoding.UTF8.GetString(store.SerializeSnapshot(reloaded));
        Check(rawJson.Contains("\"trackedSeconds\": 900") && !rawJson.Contains("\"trackedSeconds\": 0"),
            "Zero TrackedSeconds should be omitted from serialized JSON.");

        // Soft delete ends active focus and saves delta.
        using var runtime2 = new AppRuntime(new AppDataStore(Path.Combine(directory, "focus-delete.json")), false) { UtcNow = () => clock };
        runtime2.Initialize();
        var disposableTask = new TodoTask { Title = "待删除专注项" };
        runtime2.State.Tasks.Add(disposableTask);
        runtime2.StartFocus(disposableTask, 25);
        clock = clock.AddSeconds(50);
        runtime2.DeleteTask(disposableTask);
        Check(!runtime2.IsFocusActive && disposableTask.IsDeleted && disposableTask.TrackedSeconds == 50,
            "Soft deleting the focused task must stop focus and retain elapsed seconds.");
    }

    private static void CheckFocusAndTaskRowCachingUi(string directory)
    {
        var clock = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);
        using var runtime = new AppRuntime(new AppDataStore(Path.Combine(directory, "focus-ui.json")), false) { UtcNow = () => clock };
        runtime.Initialize();
        var task = new TodoTask { Title = "验证渲染缓存" };
        runtime.State.Tasks.Add(task);
        runtime.SaveAndRefresh();
        var widget = new FloatingWidgetWindow(runtime);
        try
        {
            widget.Show();
            var focusBar = (Border)widget.FindName("FocusBar")!;
            var taskPanel = (StackPanel)widget.FindName("TaskPanel")!;
            Check(focusBar.Visibility == Visibility.Collapsed, "FocusBar must remain collapsed while idle.");
            var rowBefore = taskPanel.Children.OfType<Border>().Single();
            runtime.Announce("无关提示更新");
            var rowAfter = taskPanel.Children.OfType<Border>().Single();
            Check(ReferenceEquals(rowBefore, rowAfter), "Unrelated announcements must reuse existing task row controls.");

            runtime.StartFocus(task, 25);
            Check(focusBar.Visibility == Visibility.Visible, "FocusBar must appear once a focus session starts.");
            var clockButton = (Button)widget.FindName("FocusClockButton")!;
            Check(Equals(clockButton.Content, "25:00"), "FocusBar clock must show formatted initial countdown.");
            var rowFocused = taskPanel.Children.OfType<Border>().Single();
            Check(!ReferenceEquals(rowBefore, rowFocused), "Starting focus must refresh the task row indicator.");

            clock = clock.AddSeconds(61);
            runtime.AdvanceFocusTick();
            Check(Equals(clockButton.Content, "23:59"), "FocusBar clock must update in place on tick.");
            var rowAfterTick = taskPanel.Children.OfType<Border>().Single();
            Check(ReferenceEquals(rowFocused, rowAfterTick), "Per-second focus tick must not rebuild the task row tree.");
        }
        finally
        {
            widget.Close();
        }
    }

    private static void CheckPaletteMatchingAndPrefixes(string directory)
    {
        using var runtime = new AppRuntime(new AppDataStore(Path.Combine(directory, "palette.json")), false);
        runtime.Initialize();
        var alpha = new TodoTask { Title = "AlphaRelease", Project = "Core" };
        var sub = new TodoTask { Title = "准备 AlphaRelease 变更说明", Project = "Docs" };
        var done = new TodoTask { Title = "已完成示例", Status = TodoStatus.Completed };
        runtime.State.Tasks.Add(alpha);
        runtime.State.Tasks.Add(sub);
        runtime.State.Tasks.Add(done);
        runtime.SaveAndRefresh();

        var entries = runtime.BuildSearchEntries();
        Check(entries.Single(h => h.Group == "操作" && h.Keywords.Contains("排程")) is not null,
            "Schedule command keyword must remain uniquely identifiable.");
        Check(entries.Single(h => h.Group == "待办" && h.Label.StartsWith("AlphaRelease")) is { CompleteAction: not null, FocusAction: not null },
            "Incomplete task hits must expose quick complete and focus actions.");
        Check(entries.Single(h => h.Group == "待办" && h.Label.StartsWith("已完成示例")) is { CompleteAction: null, FocusAction: null },
            "Completed task hits must not expose complete or focus actions.");

        var ranked = PaletteQuery.Filter(entries, "AlphaRelease");
        Check(ranked.Count >= 2 && ranked[0].Label == "AlphaRelease",
            "Exact title matches must rank ahead of substring matches.");

        var subsequence = PaletteQuery.Filter(entries, "AR");
        Check(subsequence.Any(h => h.Label == "AlphaRelease"),
            "ASCII ordered subsequence queries must match task titles.");

        var commandsOnly = PaletteQuery.Filter(entries, "> 置顶");
        Check(commandsOnly.Count > 0 && commandsOnly.All(h => h.Group is "操作" or "主题"),
            "The '>' prefix must restrict palette hits to commands and themes.");

        var fullWidthCommands = PaletteQuery.Filter(entries, "＞ 主题");
        Check(fullWidthCommands.Count > 0 && fullWidthCommands.All(h => h.Group is "操作" or "主题"),
            "Full-width '＞' prefix must also work for command mode.");

        string? captured = null;
        var quickCreate = PaletteQuery.Filter(entries, "+ 明天 10:00 对齐方案 #产品 !高", text => captured = text);
        Check(quickCreate.Count == 1 && quickCreate[0].Group == "创建",
            "The '+' prefix must offer a single quick-create hit.");
        quickCreate[0].Open();
        Check(captured == "明天 10:00 对齐方案 #产品 !高", "Quick-create command must pass the trimmed text verbatim.");

        var fallback = PaletteQuery.Filter(entries, "完全不存在的新事项XYZ", text => captured = text);
        Check(fallback.Count == 1 && fallback[0].Group == "创建",
            "Zero-hit plain queries should offer a quick-create fallback hit.");

        runtime.StartFocus(alpha, 25);
        var activeEntries = runtime.BuildSearchEntries();
        Check(activeEntries.Any(h => h.Group == "操作" && h.Label.StartsWith("暂停当前专注")),
            "Active focus controls must surface in command palette while a session is running.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Focus/palette regression: " + message);
    }
}
