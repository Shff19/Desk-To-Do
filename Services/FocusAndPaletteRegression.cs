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
        CheckDelayedFocusActions(directory);
        CheckExitRetry(directory);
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
        var lastTask = reloaded.Tasks.Single(t => t.TrackedSeconds == 75);
        Check(reloaded.TaskActivities.Count(a => a.TaskId == lastTask.Id && a.Action == "专注记录") == 1,
            "Exiting after an explicit save must log the active session exactly once.");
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

    private static void CheckDelayedFocusActions(string directory)
    {
        var now = new DateTime(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);
        using var runtime = new AppRuntime(new AppDataStore(Path.Combine(directory, "delayed-focus.json")), false) { UtcNow = () => now };
        var first = new TodoTask { Title = "手动结束" };
        var second = new TodoTask { Title = "切换任务" };
        runtime.State.Tasks.Add(first);
        runtime.State.Tasks.Add(second);
        runtime.StartFocus(first, 15);
        now = now.AddMinutes(2);
        runtime.ToggleFocusPause();
        runtime.ToggleFocusPause();
        now = now.AddHours(3);
        Check(runtime.GetLiveTrackedSeconds(first) == 900 && runtime.FocusElapsedSeconds == 900,
            "Overdue countdown totals must already be capped before the next UI tick.");
        runtime.StopFocus();
        Check(first.TrackedSeconds == 900, "Manual stop before a delayed tick must cap the entire session.");
        runtime.StartFocus(second, 25);
        now = now.AddHours(1);
        runtime.StartFocus(first, 15);
        Check(second.TrackedSeconds == 1500, "Switching tasks must not count sleep past the countdown target.");
        now = now.AddHours(1);
        runtime.SetFocusDuration(null);
        now = now.AddSeconds(33);
        runtime.StopFocus();
        Check(first.TrackedSeconds == 1833, "A mode change must cap only the preceding countdown, not stopwatch time.");
        runtime.StartFocus(second, 15);
        now = now.AddHours(1);
        runtime.ToggleTaskCompleted(second, true);
        Check(second.TrackedSeconds == 2400 && !runtime.IsFocusActive, "Completing a task before a delayed tick must respect the cap.");
    }

    private static void CheckExitRetry(string directory)
    {
        var now = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
        var store = new AppDataStore(Path.Combine(directory, "exit-retry.json"));
        byte[] original;
        using (var runtime = new AppRuntime(store, false) { UtcNow = () => now })
        {
            runtime.Initialize();
            var task = new TodoTask { Title = "退出重试" };
            runtime.State.Tasks.Add(task);
            runtime.SaveAndRefresh();
            original = File.ReadAllBytes(store.DataFilePath);
            runtime.StartFocus(task);
            now = now.AddSeconds(70);
            using (var locked = new FileStream(store.DataFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(!runtime.TryPrepareForExit() && !runtime.IsExiting && runtime.IsFocusRunning
                    && runtime.State.TaskActivities.Count == 0 && task.TrackedSeconds == 70,
                    "A blocked exit must retain live focus without logging an ended session.");
            }
            now = now.AddSeconds(10);
            Check(runtime.TryPrepareForExit() && runtime.IsExiting && !runtime.IsFocusActive,
                "Retrying the exit after unlock must save and stop the session.");
        }
        var saved = store.Load();
        Check(saved.Tasks.Single().TrackedSeconds == 80 && saved.TaskActivities.Single().Action == "专注记录"
            && File.ReadAllBytes(store.DataFilePath + ".previous.json").SequenceEqual(original),
            "Exit and disposal must save the session and rotate the last good file exactly once.");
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
            var refreshes = 0;
            runtime.StateChanged += (_, _) => refreshes++;
            runtime.Announce("无关提示更新");
            var rowAfter = taskPanel.Children.OfType<Border>().Single();
            Check(ReferenceEquals(rowBefore, rowAfter), "Unrelated announcements must reuse existing task row controls.");
            Check(((TextBlock)widget.FindName("NoticeText")!).Text == "无关提示更新" && refreshes == 0,
                "A notice must update immediately without broadcasting a workspace change.");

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

            var other = new TodoTask { Title = "另一个待办", Project = "甲:乙", Category = "丙" };
            runtime.State.Tasks.Add(other);
            runtime.SaveAndRefresh();
            Border Row(TodoTask item) => taskPanel.Children.OfType<Border>().Single(b => b.Tag == item);
            var otherRow = Row(other);
            Check(ReferenceEquals(Row(task), rowFocused), "Adding an unrelated task should preserve the focused row.");
            other.Project = "甲";
            other.Category = "乙:丙";
            runtime.SaveAndRefresh();
            Check(!ReferenceEquals(Row(other), otherRow) && ReferenceEquals(Row(task), rowFocused),
                "Changing fields containing delimiters must invalidate only the affected row.");
            otherRow = Row(other);
            runtime.ToggleFocusPause();
            Check(ReferenceEquals(Row(other), otherRow) && !ReferenceEquals(Row(task), rowFocused),
                "Pausing should update the focus indicator without replacing unrelated controls.");

            runtime.State.Settings.WidgetTheme = "night";
            runtime.State.Settings.Reminders.HighlightColor = "#A51F3D";
            other.DueDate = DateTime.Today.AddDays(-1);
            runtime.SaveAndRefresh();
            var highlighted = Row(other);
            var title = ((Grid)highlighted.Child).Children.OfType<StackPanel>().First().Children.OfType<TextBlock>().First();
            System.Windows.Media.Color ColorOf(System.Windows.Media.Brush brush) => ((System.Windows.Media.SolidColorBrush)brush).Color;
            Check(TypographySettings.Contrast(ColorOf(title.Foreground), ColorOf(highlighted.Background)) >= 4.5
                && runtime.State.Settings.Reminders.HighlightColor == "#A51F3D",
                "Dark reminder text must stay readable without rewriting the saved highlight preference.");
            ((Slider)widget.FindName("TextOpacitySlider")!).Value = 40;
            ((Slider)widget.FindName("ContentOpacitySlider")!).Value = 60;
            Check(ReferenceEquals(Row(other), highlighted) && ColorOf(title.Foreground).A == 102 && ColorOf(highlighted.Background).A == 153,
                "Highlighted rows must follow text and content opacity independently without rebuilding.");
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
        var exact = new TodoTask { Title = "今天", TrackedSeconds = 123, Checklist = [new() { Title = "核对清单" }] };
        runtime.State.Tasks.Add(exact);
        runtime.State.Tasks.Add(new TodoTask { Title = "今天交稿", UpdatedAt = exact.UpdatedAt.AddMinutes(1) });
        var withTime = runtime.BuildSearchEntries();
        Check(PaletteQuery.Filter(withTime, "今天").First() is { Group: "待办" } best && best.Label.Contains("2m"),
            "An exact title with a time suffix must outrank a command substring and a newer title prefix.");
        Check(PaletteQuery.Filter(entries, "alpha   CORE").Single().Label == "AlphaRelease",
            "All query words must match across title and metadata, ignoring case and extra whitespace.");
        Check(TaskQueryService.MatchesQuery(exact, "核对清单"), "Widget and management search must include checklist titles.");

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
