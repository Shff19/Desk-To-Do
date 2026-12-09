using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal static partial class RegressionValidation
{
    private static void RunPlanningChecks(string directory)
    {
        var wednesday = new DateTime(2032, 1, 28);
        const string input = "周五 14:00 校对译稿 #手册 !高";
        var all = QuickCaptureParser.Analyze(input, null, "", wednesday);
        var friday = wednesday.AddDays(2);
        Check(all.Title == "校对译稿" && all.DueDate == friday && all.ReminderAt == friday.AddHours(14)
            && all.Project == "手册" && all.Priority == TodoPriority.High, "Preview resolves all four capture fields.");
        var noDeadline = QuickCaptureParser.Analyze(input, null, "", wednesday, QuickField.Deadline);
        var noReminder = QuickCaptureParser.Analyze(input, null, "", wednesday, QuickField.Reminder);
        var noPriority = QuickCaptureParser.Analyze(input, null, "", wednesday, QuickField.Priority);
        Check(noDeadline.DueDate is null && noDeadline.Title == "周五 校对译稿" && noDeadline.ReminderAt == all.ReminderAt,
            "Declining the deadline must keep its text and the independently chosen reminder.");
        Check(noReminder.ReminderAt is null && noReminder.Title == "14:00 校对译稿" && noReminder.DueDate == friday,
            "Declining the reminder must keep its text and the deadline.");
        Check(noPriority.Title == "校对译稿 !高" && noPriority.Priority == TodoPriority.Normal
            && QuickCaptureParser.Analyze(input, null, "", wednesday, all.Fields).Title == input, "Literal metadata must not be lost.");
        var prefixTag = QuickCaptureParser.Analyze("#123 周五 14:00 校对译稿", null, "", wednesday, QuickField.Project);
        var noHiddenField = QuickCaptureParser.Analyze("明天 #123", null, "", wednesday, QuickField.Project);
        Check(prefixTag.Title == "#123 校对译稿" && prefixTag.DueDate == friday && prefixTag.ReminderAt == all.ReminderAt,
            "Preserving a leading tag must not disable an independently accepted date or time.");
        Check(noHiddenField.Title == "明天 #123" && noHiddenField.Fields == QuickField.None,
            "Keeping a literal tag must not create a deadline absent from the preview.");
        Check(!ShortcutTarget.TryCaptureSource("javascript:alert(1)", out _) && ShortcutTarget.TryCaptureSource("\"C:\\work\\手册.docx\"", out var path)
            && path == "C:\\work\\手册.docx", "Capture only records an explicit valid file or web reference.");

        CheckPlanPersistence(directory, wednesday);
        CheckPlanningSurfaces(directory);
    }

    private static void CheckPlanPersistence(string directory, DateTime day)
    {
        var store = new AppDataStore(Path.Combine(directory, "plans.json"));
        using var runtime = new AppRuntime(store, false);
        var legacy = JsonSerializer.Deserialize<TodoTask>("""{"Title":"既有无期事项"}""")!;
        runtime.State.Tasks.Add(legacy);
        runtime.AddQuickTask("研究术语工具", null, "");
        var idea = runtime.State.Tasks.Last();
        Check(idea.NeedsTriage && !TaskQueryService.IsToday(idea, day.AddDays(1)) && idea.DueDate is null && !legacy.NeedsTriage,
            "Only an unfiled new capture belongs to the inbox; tomorrow must not bring a false deadline.");
        runtime.FinishTriage(idea);
        Check(!TaskQueryService.Filter(store.Load().Tasks, "inbox", day).Any(), "An explicitly filed undated task stays out of the inbox after restart.");

        var leapYear = DateTime.Today.Year + 1;
        while (!DateTime.IsLeapYear(leapYear)) leapYear++;
        var due = new DateTime(leapYear, 1, 31);
        day = due.AddDays(-3);
        var manuscript = new TodoTask { Title = "客户手册", StartDate = day, DueDate = due, ReminderAt = due.AddHours(9),
            Repeat = RepeatRule.Monthly, RepeatAnchorDay = 31, SourceTarget = @"C:\work\客户手册.docx",
            Checklist = [new() { Title = "核对术语表" }, new() { Title = "汇总" }] };
        runtime.State.Tasks.Add(manuscript);
        Check(TaskQueryService.IsDaySuggestion(manuscript, day.AddDays(1)), "A multi-day task must be offered after its start day.");
        runtime.PlanForDay(idea, day);
        runtime.PlanForDay(manuscript, day);
        runtime.MoveInDayPlan(manuscript, -1);
        var restored = store.Load();
        Check(TaskQueryService.Sort(TaskQueryService.Filter(restored.Tasks, "myday", day), "plan").Select(t => t.Id)
            .SequenceEqual(new[] { manuscript.Id, idea.Id }), "Manual order must survive saving.");
        Check(runtime.SetDayPlan(manuscript, day, 840, 60) && !runtime.SetDayPlan(idea, day, 870, 30)
            && idea.Plan!.StartMinute is null && runtime.SetDayPlan(idea, day, 900, 30), "Overlaps must not replace a block; adjacent slots may be used.");
        Check(!runtime.SetDayPlan(idea, day, 1410, 60) && idea.Plan!.StartMinute == 900, "An out-of-day block must leave the last valid plan intact.");
        Check(TaskQueryService.IsDaySuggestion(idea, day.AddDays(1)), "Yesterday's unfinished choice is still a suggestion today.");
        runtime.PlanForDay(manuscript, day.AddDays(1));
        Check(manuscript.Plan is { StartMinute: 840, Minutes: 60 } && manuscript.StartDate == day && manuscript.DueDate == due
            && manuscript.ReminderAt == due.AddHours(9) && manuscript.RepeatAnchorDay == 31, "Moving a work day must preserve clock, delivery date, reminder and repeat anchor.");
        var backup = Path.Combine(directory, "planned-backup.json");
        AppDataStore.Export(runtime.State, backup);
        var fromBackup = AppDataStore.ReadBackup(backup).Tasks.Single(t => t.Id == manuscript.Id);
        Check(fromBackup.Plan == manuscript.Plan && fromBackup.SourceTarget == manuscript.SourceTarget, "Full backup must round-trip plans and source references.");
        runtime.ToggleTaskCompleted(manuscript, true);
        var feb = runtime.State.Tasks.Single(t => t.Id == manuscript.NextOccurrenceId);
        runtime.ToggleTaskCompleted(feb, true);
        var march = runtime.State.Tasks.Single(t => t.Id == feb.NextOccurrenceId);
        Check(feb.DueDate == new DateTime(leapYear, 2, 29) && march.DueDate == new DateTime(leapYear, 3, 31)
            && feb.Plan is null && march.Plan is null && !march.NeedsTriage, "New occurrences must not inherit personal plans or drift after February.");
        runtime.ClearDayPlan(idea);
        Check(idea.Plan is null && !idea.NeedsTriage, "Removing a plan must not send an item back to the inbox.");
    }

    private static void CheckPlanningSurfaces(string directory)
    {
        var store = new AppDataStore(Path.Combine(directory, "planning-ui.json"));
        var runtime = new AppRuntime(store, false);
        runtime.State.Settings.WidgetAlwaysOnTop = false;
        runtime.State.QuickDraft.RelativeDays = 0; // Empty draft written by 2.24.
        var widget = new FloatingWidgetWindow(runtime);
        var main = new MainWindow(runtime);
        runtime.AttachWindows(main, widget);
        var today = DateTime.Today;
        try
        {
            widget.Show();
            DrainDispatcher();
            widget.ShowQuickCapture();
            Named<TextBox>(widget, "QuickTitleBox").Text = "跟进 #123 工单";
            var project = Named<CheckBox>(widget, "PreviewProject");
            Check(project.Visibility == Visibility.Visible, "The recognized project must be shown before save.");
            project.IsChecked = false;
            project.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Named<TextBox>(widget, "QuickSourceBox").Text = "https://example.com/tickets/123";
            runtime.PersistState();
            var draft = store.Load().QuickDraft;
            Check(draft.LiteralFields == QuickField.Project && draft.SourceTarget.EndsWith("/123"), "Literal choices and source must survive a draft reload.");
            widget.RestoreQuickDraft();
            Call(widget, "SaveQuickTask");
            var capture = store.Load().Tasks.Single();
            Check(capture.Title == "跟进 #123 工单" && capture.Project == "" && capture.NeedsTriage && capture.DueDate is null
                && capture.SourceTarget == draft.SourceTarget && store.Load().QuickDraft.Title == "", "Submission must match the visible preview and clear the draft.");
            CheckCaptureReturn(runtime, widget, store);

            var task = new TodoTask { Title = "客户手册", StartDate = today.AddDays(-1), DueDate = today.AddDays(2), Notes = "术语表",
                ReminderAt = today.AddDays(2).AddHours(9), Repeat = RepeatRule.Monthly, RepeatAnchorDay = today.AddDays(2).Day,
                Checklist = [new() { Title = "核对术语表" }, new() { Title = "汇总" }] };
            var urgent = new TodoTask { Title = "今天交付", DueDate = today };
            runtime.State.Tasks.Add(task);
            runtime.State.Tasks.Add(urgent);
            runtime.PlanForDay(task, today.AddDays(-1));
            widget.ShowPersonalView("myday");
            var actions = Named<StackPanel>(widget, "DayActionsPanel");
            var candidates = Descendants(actions).OfType<ComboBox>().Single();
            candidates.SelectedValue = task;
            Check(candidates.Text.Contains("建议") && candidates.Text.Contains(task.Title), "Yesterday's unfinished manuscript must be available as a suggestion.");
            Descendants(actions).OfType<Button>().Single(b => Equals(b.Content, "加入今天")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var row = Named<StackPanel>(widget, "TaskPanel").Children.OfType<Border>().Single();
            Check(Descendants(row).OfType<TextBlock>().Any(t => t.Text == "核对术语表"), "The floating row must name the actual next step.");
            Descendants(row).OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!task.IsCompleted && task.NextStep?.Title == "汇总", "Checking a named next step must not complete its parent.");
            Check(Descendants(Named<StackPanel>(widget, "DayActionsPanel")).OfType<Expander>().Any(x => x.Header.ToString()!.Contains("今天 1")),
                "A real deadline must remain visible even outside the selected day plan.");

            var job = new Job { Client = "测试客户", WindowStart = today.AddDays(-1), WindowEnd = today.AddDays(3), MissingFiles = ["术语表.xlsx"] };
            runtime.State.Jobs.Add(job);
            runtime.State.Shortcuts.Add(new QuickShortcut { Name = "工作目录", Target = @"C:\工作\术语表" });
            runtime.SaveAndRefresh();
            CheckPaletteSelection(runtime, widget, task);
            runtime.BuildSearchEntries().Single(h => h.Group == "操作" && h.Keywords.Contains("排程")).Open();
            var calendar = Named<StackPanel>(widget, "CalendarPanel");
            Check(Descendants(calendar).OfType<Expander>().Any(e => e.Header.ToString()!.Contains("不占工作时段")), "Job windows must appear outside the time grid.");
            var scheduler = Descendants(calendar).OfType<Expander>().Single(e => e.Header.ToString()!.StartsWith("安排 /"));
            Check(scheduler.IsExpanded, "The scheduling command must open the day picker.");
            var selectors = Descendants(scheduler).OfType<ComboBox>();
            selectors.Single(b => AutomationProperties.GetName(b) == "排程待办").SelectedItem = task;
            selectors.Single(b => AutomationProperties.GetName(b) == "工作时长").SelectedIndex = 1;
            var slot = Descendants(scheduler).OfType<Button>().Single(b => Equals(b.Tag, 840));
            Check(slot.AllowDrop, "Half-hour slots must accept a dragged task.");
            slot.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(task.Plan is { StartMinute: 840, Minutes: 60 } && task.DueDate == today.AddDays(2)
                && Descendants(calendar).OfType<TextBlock>().Any(t => t.Text.Contains("已排 60 分钟")), "Day scheduling must count work minutes only.");
            CheckCalendarDrops(widget, calendar, task, urgent, today);

            widget.SetCalendarMode(false, CalendarView.Day);
            Named<Button>(widget, "PersonalSlotButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!Named<StackPanel>(widget, "TaskPanel").IsVisible, "An active job may take focus in automatic mode.");
            runtime.ApplyJobAction(job.Id, JobActionKind.RecordWaiver, null, "测试弃权");
            Check(Named<StackPanel>(widget, "TaskPanel").IsVisible && !Named<StackPanel>(widget, "IntakeBody").IsVisible,
                "Archived-only workspaces must return to the personal list with the intake folded.");
            Named<Button>(widget, "IdleIntakeToggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Named<Button>(widget, "ImportJobButton").IsVisible, "The first new job must be reachable from an idle workspace.");
            runtime.IngestJobText("未识别示例");
            Check(!Named<StackPanel>(widget, "TaskPanel").IsVisible, "Pending intake alone must activate the job surface.");
            var intake = runtime.State.Intake.Single();
            var correct = Descendants(widget).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "修正待识别进件");
            CheckCorrectionDialog(correct, widget, intake, "仍是普通文本", expectSuccess: false);
            Check(intake.Disposition == IntakeDisposition.Unrecognized && intake.Excerpt == "未识别示例", "A failed or cancelled retry must preserve the original intake.");
            main.Show();
            Named<TabControl>(main, "WorkspaceTabs").SelectedIndex = 3;
            Descendants(main).OfType<Button>().Single(b => Equals(b.Tag, "intake")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var workbenchCorrect = Descendants(main).OfType<Button>().Single(b => Equals(b.Content, "修正并重新解析…"));
            CheckCorrectionDialog(workbenchCorrect, main, intake, "客户: 修正客户\n语对: en-US > zh-CN", expectSuccess: true);
            Check(store.Load().Intake.Single().Id == intake.Id && intake.Disposition == IntakeDisposition.PendingConfirmation
                && runtime.State.Jobs.Count == 1, "Workbench correction must update the same intake and wait for confirmation.");
            runtime.RejectIntake(intake.Id);
            Check(Named<StackPanel>(widget, "TaskPanel").IsVisible, "Rejected intake must not keep the job surface active.");
        }
        finally
        {
            runtime.Dispose();
            widget.Close();
            main.Close();
            DrainDispatcher();
        }
    }

    private static void SendKey(UIElement element, Key key, RoutedEvent keyEvent)
    {
        var source = PresentationSource.FromVisual(element)!;
        element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = keyEvent });
    }

    private static void CheckCorrectionDialog(Button open, Window owner, IntakeItem intake, string text, bool expectSuccess)
    {
        var hadExcerpt = false;
        var stillOpen = false;
        owner.Dispatcher.BeginInvoke(() =>
        {
            var dialog = owner.OwnedWindows.Cast<Window>().Single(w => w.IsVisible && w.Title == "修正待识别进件");
            try
            {
                var editor = Descendants(dialog).OfType<TextBox>().Single();
                hadExcerpt = editor.Text == intake.Excerpt;
                editor.Text = text;
                Descendants(dialog).OfType<Button>().Single(b => Equals(b.Content, "重新解析")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                stillOpen = dialog.IsVisible && editor.Text == text;
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(hadExcerpt && stillOpen == !expectSuccess, "Correction should start with the excerpt and keep invalid edits available for retry.");
    }

    private static void CheckCaptureReturn(AppRuntime runtime, FloatingWidgetWindow widget, AppDataStore store)
    {
        var title = Named<TextBox>(widget, "QuickTitleBox");
        var existing = runtime.State.Tasks.Count;
        var returned = 0;
        widget.ShowQuickCaptureFromHotkey(() => returned++);
        DrainDispatcher();
        Check(title.IsKeyboardFocused, $"A hotkey capture must place the caret in the title (widget active: {widget.IsActive}, title visible: {title.IsVisible}, focus: {Keyboard.FocusedElement}).");
        title.Text = "快记后归还焦点";
        Named<Button>(widget, "QuickDueTomorrow").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        SendKey(title, Key.Enter, Keyboard.PreviewKeyDownEvent);
        DrainDispatcher();
        Check(runtime.State.Tasks.Count == existing + 1 && runtime.State.Tasks.Last().DueDate == DateTime.Today.AddDays(1),
            $"Enter must submit exactly one task with tomorrow's deadline (added: {runtime.State.Tasks.Count - existing}, due: {runtime.State.Tasks.Last().DueDate}).");
        Check(returned == 1 && widget.IsVisible, "Enter must return focus once and preserve a previously visible widget.");
        runtime.SetWidgetVisibility(false);
        widget.ShowQuickCaptureFromHotkey(() => returned++);
        DrainDispatcher();
        title.Text = "暂存灵感";
        Check(Named<CheckBox>(widget, "PreviewDeadline").Visibility == Visibility.Collapsed, "A new capture after submission must have no deadline.");
        SendKey(title, Key.Escape, Keyboard.PreviewKeyDownEvent);
        DrainDispatcher();
        Check(returned == 2 && !widget.IsVisible && runtime.State.Tasks.Count == existing + 1 && store.Load().QuickDraft.Title == title.Text,
            "Escape must preserve the draft and restore both the previous window and the hidden widget.");
        runtime.SetWidgetVisibility(true);
    }

    private static void CheckCalendarDrops(FloatingWidgetWindow widget, StackPanel calendar, TodoTask task, TodoTask other, DateTime today)
    {
        var originalDue = task.DueDate!.Value;
        var originalReminder = task.ReminderAt;
        var originalAnchor = task.RepeatAnchorDay;
        var controls = Descendants(calendar).OfType<Button>();
        Descendants(calendar).OfType<ComboBox>().Single(b => AutomationProperties.GetName(b) == "工作时长").SelectedIndex = 0;
        Drop(controls.Single(b => Equals(b.Tag, 900)), task);
        Drop(controls.Single(b => Equals(b.Tag, 930)), other);
        Check(task.Plan is { StartMinute: 900, Minutes: 60 } && other.Plan is null,
            "Moving an hour block must keep its length; dropping another task on its second half must leave both intact.");
        Drop(controls.Single(b => Equals(b.Content, "›")), task);
        Check(task.Plan == new DayPlan(today.AddDays(1), 0, 900, 60) && task.DueDate == originalDue
            && task.ReminderAt == originalReminder && task.Repeat == RepeatRule.Monthly && task.RepeatAnchorDay == originalAnchor,
            "Dragging onto the next day must only move the work block.");
        var plan = task.Plan;
        foreach (var view in new[] { CalendarView.Week, CalendarView.Month })
        {
            var deadline = view == CalendarView.Week ? originalDue.AddDays(1) : originalDue.AddDays(2);
            widget.SetCalendarMode(true, view, deadline);
            Drop(controls.Single(b => Equals(b.Tag, deadline)), task);
            Check(task.Plan == plan && task.DueDate == deadline && task.ReminderAt == deadline.AddHours(9)
                && task.RepeatAnchorDay == deadline.Day, "A drop on a week/month date cell must retain the explicit deadline-change behavior.");
        }

        static void Drop(Button target, TodoTask dropped)
        {
            // WPF constructs DragEventArgs internally during an OLE drag; route the same event to the live control.
            var e = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
                null, [new DataObject(typeof(TodoTask), dropped), DragDropKeyStates.None, DragDropEffects.Move, target, new Point()], null)!;
            e.RoutedEvent = DragDrop.DropEvent;
            target.RaiseEvent(e);
            Check(target.AllowDrop && e.Handled, "A calendar drop target must handle the task drop.");
        }
    }

    private static void CheckPaletteSelection(AppRuntime runtime, Window owner, TodoTask task)
    {
        var groups = new HashSet<string>();
        owner.Dispatcher.BeginInvoke(() =>
        {
            var dialog = Application.Current.Windows.OfType<WorkspaceSearchWindow>().Single();
            try
            {
                Named<TextBox>(dialog, "QueryBox").Text = "术语表";
                var results = Named<ListBox>(dialog, "Results");
                var hits = results.Items.Cast<WorkspaceHit>().ToList();
                groups.UnionWith(hits.Select(h => h.Group));
                results.SelectedItem = hits.FirstOrDefault(h => h.Group == "子任务");
                SendKey(dialog, Key.Enter, Keyboard.PreviewKeyDownEvent);
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        runtime.ShowWorkspaceSearch(owner);
        DrainDispatcher();
        Check(groups.SetEquals(["待办", "子任务", "作业单", "快捷入口"]), "One query must return all matching object groups.");
        var details = Application.Current.Windows.OfType<TaskDetailsWindow>().Single();
        Check(Descendants(details).OfType<CheckBox>().Any(b => Equals(b.Tag, task.Checklist[0].Id) && b.IsKeyboardFocused),
            "Enter on a subtask must open and focus that exact checklist row.");
        details.Close();
    }
}
