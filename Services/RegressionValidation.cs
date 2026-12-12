using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal static partial class RegressionValidation
{
    // Call on the Application startup STA, with App.xaml resources loaded, before normal runtime creation.
    // The caller owns this existing, unique temporary directory and removes it after Run returns/throws.
    public static void Run(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Check(Directory.Exists(directory), "The isolated regression directory must already exist.");
        Check(!File.Exists(Path.Combine(directory, "model.json")) && !File.Exists(Path.Combine(directory, "ui.json")),
            "Regression files must not already exist; supply a fresh isolated directory.");
        var application = Application.Current ?? throw new InvalidOperationException("A WPF Application is required.");
        Check(application.Dispatcher.CheckAccess() && Thread.CurrentThread.GetApartmentState() == ApartmentState.STA,
            "Run regression validation on the Application's STA dispatcher.");
        Check(application.Windows.Count == 0, "Run regression validation before creating normal application windows.");
        RunReminderChecks(directory);
        RunModelChecks(directory);
        WorkspaceRegression.Run(directory);
        RunPersistenceChecks(directory);
        RunBackgroundSaveChecks(directory);
        RunUsabilityChecks(directory);
        RunUiChecks(directory);
        RunCalendarChecks(directory);
        RunWorkspaceMigrationChecks(directory);
        RunExtremeDateChecks(directory);
        RunAppearanceCacheChecks();
        MaintenanceRegression.Run(directory);
        AuditRegression.Run(directory);
        JobRegression.Run(directory);
        RunPlanningChecks(directory);
        FocusAndPaletteRegression.Run(directory);
    }

    private static void RunCalendarChecks(string directory)
    {
        var leap = new DateTime(2032, 2, 29);
        var days = CalendarLayout.Days(leap, CalendarView.Month);
        Check(days.Length == 42 && days[0].DayOfWeek == DayOfWeek.Monday && days.Contains(leap), "Month grid must include leap day and start on Monday.");
        var week = CalendarLayout.Days(new DateTime(2027, 1, 1), CalendarView.Week);
        Check(week[0] == new DateTime(2026, 12, 28) && week[^1] == new DateTime(2027, 1, 3), "Week must span year boundaries.");
        Check(CalendarLayout.Move(new DateTime(2032, 1, 31), CalendarView.Month, 1) == leap, "Month navigation must clamp to leap month's end.");
        Check(CalendarLayout.Range(new DateTime(2026, 12, 15), CalendarView.Quarter) == (new DateTime(2026, 10, 1), new DateTime(2026, 12, 31)), "Quarter bounds must include the full last quarter.");
        Check(CalendarLayout.Move(new DateTime(2026, 12, 31), CalendarView.Quarter, 1) == new DateTime(2027, 3, 31), "Quarter navigation must cross years.");
        Check(CalendarLayout.Move(leap, CalendarView.Year, 1) == new DateTime(2033, 2, 28), "Year navigation must clamp leap day.");
        Check(CalendarLayout.Days(leap, CalendarView.Quarter).Length == 3 && CalendarLayout.Days(leap, CalendarView.Year).Length == 12, "Overview grids must contain three or twelve months.");
        Check(CalendarLayout.Parse("invalid") == CalendarView.Day, "Unknown saved calendar mode must fall back to day.");
        using var runtime = new AppRuntime(new AppDataStore(Path.Combine(directory, "calendar.json")), false);
        runtime.State.Settings.WidgetOpacityPercent = 45;
        runtime.State.Settings.BackgroundOpacityPercent = 100;
        runtime.State.Tasks.Add(new TodoTask { Title = "Calendar visible", DueDate = leap });
        runtime.State.Tasks.Add(new TodoTask { Title = "Calendar trash", DueDate = leap, DeletedAt = leap });
        runtime.State.Tasks.Add(new TodoTask { Title = "Calendar completed hidden", DueDate = leap.AddDays(-1), Status = TodoStatus.Completed, ShowOnWidget = false });
        runtime.State.Tasks.Add(new TodoTask { Title = "Calendar next month", DueDate = leap.AddDays(1) });
        runtime.State.Tasks.Add(new TodoTask { Title = "Calendar undated" });
        runtime.State.Tasks.Add(new TodoTask { Title = "Calendar start fallback", StartDate = leap.AddDays(-2) });
        runtime.State.Tasks.Add(new TodoTask { Title = "Calendar reminder fallback", ReminderAt = leap.AddDays(-3).AddHours(12) });
        runtime.State.Tasks.Add(new TodoTask { Title = "Calendar previous year", DueDate = new DateTime(2031, 12, 31) });
        runtime.State.Tasks.Add(new TodoTask { Title = "Calendar next quarter", DueDate = new DateTime(2032, 4, 1) });
        var expected = new Dictionary<CalendarView, int> { [CalendarView.Day] = 1, [CalendarView.Week] = 4, [CalendarView.Month] = 4, [CalendarView.Quarter] = 5, [CalendarView.Year] = 6, [CalendarView.All] = 8 };
        foreach (var (view, count) in expected)
        {
            var selection = CalendarLayout.Tasks(runtime.State.Tasks, leap, view).ToArray();
            Check(selection.Length == count, $"{view} export must include exactly its period, including completed/hidden tasks and fallbacks.");
            var csv = TaskExport.Csv(selection);
            var ics = TaskExport.Calendar(selection);
            Check(!csv.Contains("Calendar trash") && !ics.Contains("Calendar trash"), "Scoped exports must exclude trash.");
            Check(csv.Contains("Calendar undated") == (view == CalendarView.All) && !ics.Contains("Calendar undated"), "All CSV must include undated tasks; ICS must omit them.");
        }
        var calendar = new FloatingWidgetWindow(runtime);
        var dialog = new Window { Content = new TextBlock { Text = "Solid dialog" }, Width = 400, Height = 200, ResizeMode = ResizeMode.NoResize };
        ThemedWindows.Prepare(dialog);
        try
        {
            calendar.Show(); dialog.Show();
            var frame = new DispatcherFrame();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            var loadedTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            loadedTimer.Tick += (_, _) => { if (calendar.IsLoaded && dialog.IsLoaded || DateTime.UtcNow >= deadline) frame.Continue = false; };
            loadedTimer.Start();
            try { Dispatcher.PushFrame(frame); } finally { loadedTimer.Stop(); }
            Check(calendar.IsLoaded && dialog.IsLoaded, "Calendar and dialog must finish loading before surface checks.");
            Named<Button>(calendar, "CalendarModeButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(runtime.State.Settings.CalendarModeEnabled && Named<Button>(calendar, "CalendarModeButton").ContextMenu is null, "Calendar toolbar button must switch directly without a menu.");
            Check(Descendants(Named<StackPanel>(calendar, "CalendarPanel")).OfType<TextBlock>().Any(t => t.Text == "日历模式"), "Calendar view must have a clear title.");
            var modeRow = Descendants(Named<StackPanel>(calendar, "CalendarPanel")).OfType<WrapPanel>().Single();
            Check(modeRow.Children.OfType<Button>().Last().Name == "CalendarExportButton", "Export must follow the All range button.");
            var exportDialog = new CalendarExportWindow(runtime, leap, CalendarView.Month);
            try
            {
                Check(exportDialog.StartDate == new DateTime(2032,2,1) && exportDialog.EndDate == leap && exportDialog.SelectedView == CalendarView.Month, "Export must show both inclusive month boundaries.");
                var rangePicker = Descendants(exportDialog).OfType<ComboBox>().Single();
                foreach (var view in Enum.GetValues<CalendarView>().Where(v=>v!=CalendarView.All))
                {
                    rangePicker.SelectedItem = rangePicker.Items.Cast<ComboBoxItem>().Single(i => i.Tag is CalendarView mode && mode == view);
                    var bounds = CalendarLayout.Range(leap, view);
                    Check(exportDialog.StartDate == bounds.Start && exportDialog.EndDate == bounds.End && exportDialog.CanExport, "Preset export dates must match the chosen range.");
                }
                var pickers = Descendants(exportDialog).OfType<DatePicker>().ToArray();
                Check(pickers.Length == 2, "Export must expose two date pickers.");
                pickers[0].SelectedDate = leap.AddDays(-1); pickers[1].SelectedDate = leap;
                Check(exportDialog.IsCustom && exportDialog.CanExport && exportDialog.SelectedTasks.Length == 2, "Custom export must include both endpoints and completed tasks, excluding trash.");
                pickers[1].SelectedDate = leap.AddDays(-2);
                Check(!exportDialog.CanExport && exportDialog.SelectedTasks.Length == 0, "Reversed dates must block export.");
                pickers[1].SelectedDate = null;
                Check(!exportDialog.CanExport, "Missing dates must block export.");
                rangePicker.SelectedItem = rangePicker.Items.Cast<ComboBoxItem>().Single(i => i.Tag is CalendarView mode && mode == CalendarView.All);
                Check(exportDialog.CanExport && !pickers[0].IsEnabled && exportDialog.SelectedTasks.Any(t=>!TaskExport.DateOf(t).HasValue), "All must include undated tasks without artificial date limits.");
                rangePicker.SelectedItem = rangePicker.Items.Cast<ComboBoxItem>().Single(i => i.Tag is string tag && tag == "custom");
                Check(exportDialog.IsCustom && exportDialog.CanExport && pickers[0].IsEnabled, "Switching from All to Custom must restore editable valid dates.");
                Check(Field<DateTime>(calendar, "_calendarDate") == DateTime.Today, "Choosing export options must not navigate the calendar.");
            }
            finally { exportDialog.Close(); }
            foreach (var (view, count) in expected)
            {
                calendar.SetCalendarMode(true, view, leap);
                Check(calendar.CalendarTasks().Length == count && Named<StackPanel>(calendar, "TaskPanel").Children.Count == count, "Integrated calendar list and export must share the same range.");
                Check(Named<Expander>(calendar, "FilterExpander").Visibility == Visibility.Collapsed && Named<Border>(calendar, "WidgetSummaryCard").Visibility == Visibility.Collapsed, "Calendar mode must replace the old view, not stack both views.");
            }
            foreach (var view in new[] { CalendarView.Week, CalendarView.Month })
            {
                calendar.SetCalendarMode(true, view, leap);
                var periodCount = calendar.CalendarTasks().Length;
                Button DateButton() => Descendants(Named<StackPanel>(calendar, "CalendarPanel")).OfType<Button>().Single(b => b.Tag is DateTime date && date == leap);
                var labels = Descendants(Named<StackPanel>(calendar, "CalendarPanel")).OfType<Button>().Where(b => b.Tag is DateTime).Select(b => b.Content?.ToString()).ToArray();
                DateButton().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(runtime.State.Settings.CalendarViewMode == view.ToString() && Named<StackPanel>(calendar, "CalendarPanel").Visibility == Visibility.Visible, "Picking a date must retain the week/month calendar.");
                Check(calendar.CalendarTasks().Length == 1, "Picking a date must filter the task list to that day.");
                Check(labels.SequenceEqual(Descendants(Named<StackPanel>(calendar, "CalendarPanel")).OfType<Button>().Where(b => b.Tag is DateTime).Select(b => b.Content?.ToString())), "Date selection must preserve all calendar cells and counts.");
                DateButton().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(calendar.CalendarTasks().Length == periodCount, "Clicking the selected date again must restore the period.");
            }
            calendar.SetCalendarMode(true, CalendarView.Month, leap);
            using (var lockedData = new FileStream(runtime.DataFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                calendar.SelectCalendarDay(leap);
                calendar.SetCalendarMode(true, CalendarView.Month, leap.AddMonths(1));
                Check(!runtime.HasUnsavedChanges, "Date-only browsing must not write workspace backups or create a save error on read-locked data.");
            }
            calendar.SetCalendarMode(true, CalendarView.Day, leap);
            Call(calendar, "BeginInlineEdit", runtime.State.Tasks[0]);
            var editor = Field<Border>(calendar, "_inlineTaskEditor");
            Descendants(editor).OfType<TextBox>().First().Text = "calendar pending draft";
            calendar.SetCalendarMode(true, CalendarView.Month, leap.AddMonths(1));
            Check(runtime.State.InlineDrafts.ContainsKey(runtime.State.Tasks[0].Id) && !Named<StackPanel>(calendar, "TaskPanel").Children.OfType<Border>().Any(b => b.Tag == runtime.State.Tasks[0]), "Changing scope must preserve draft without pinning an out-of-range task.");
            calendar.SetCalendarMode(true, CalendarView.Day, leap);
            var complete = Descendants(Named<StackPanel>(calendar, "TaskPanel")).OfType<Button>().First();
            complete.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(runtime.State.Tasks[0].IsCompleted && calendar.CalendarTasks().Length == 1, "Calendar completion must retain completed tasks in their period.");
            var calendarSurface = Named<Border>(calendar, "GlassSurface");
            var dialogSurface = Descendants(dialog).OfType<Border>().First();
            Check(calendar.Opacity == 1 && ((LinearGradientBrush)calendarSurface.Background).GradientStops.All(s => s.Color.A == 255), "Legacy opacity must not fade calendar at 100%.");
            runtime.State.Settings.BackgroundOpacityPercent = 25; runtime.SaveAndRefresh();
            Check(((LinearGradientBrush)calendarSurface.Background).GradientStops.All(s => s.Color.A == 64), "Calendar must follow widget background without a hidden minimum.");
            Check(dialog.Opacity == 1 && ((SolidColorBrush)dialogSurface.Background).Color.A == 255, "Working dialogs must stay opaque even with transparent desktop settings.");
            for (var i = 0; i < 60; i++) runtime.State.Tasks.Add(new TodoTask { Title = "bulk " + i, DueDate = leap });
            calendar.SetCalendarMode(true, CalendarView.Month, leap);
            Check(calendar.CalendarTasks().Length == 64 && Named<StackPanel>(calendar, "TaskPanel").Children.Count == 50, "Export scope must not be truncated to on-screen page size.");
            Named<Button>(calendar, "MoreTasksButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(Named<StackPanel>(calendar, "TaskPanel").Children.Count == 64, "Load more must stay inside the integrated calendar.");
            var restored = new AppDataStore(runtime.DataFilePath).Load();
            Check(restored.Settings.CalendarModeEnabled && restored.Settings.CalendarViewMode == "Month", "Mode preference must survive reload.");
            calendar.SetCalendarMode(false, CalendarView.Month);
            Check(Named<StackPanel>(calendar, "CalendarPanel").Visibility == Visibility.Collapsed && Named<Expander>(calendar, "FilterExpander").Visibility == Visibility.Visible, "Returning to list must hide calendar navigation.");
        }
        finally { runtime.Dispose(); calendar.Close(); dialog.Close(); DrainDispatcher(); }
    }

    private static void RunWorkspaceMigrationChecks(string directory)
    {
        var source = new AppState();
        var task = new TodoTask { Title = "迁移事项", Notes = "多行备注\n第二行", DueDate = DateTime.Today, Repeat = RepeatRule.Weekly };
        task.Checklist.Add(new() { Title = "已填写子任务", Done = true });
        source.Tasks.Add(task);
        source.Tasks.Add(new TodoTask { Title = "回收站也保留", DeletedAt = DateTime.Now });
        source.Tasks.Add(new TodoTask { Title = "已完成也保留", Status = TodoStatus.Completed, CompletedAt = DateTime.Now });
        source.Notes.Add(new StickyNote { Title = "迁移便签", Content = "填写内容", DesktopVisible = false, DesktopLeft = 150, DesktopTop = 170 });
        source.Shortcuts.Add(new QuickShortcut { Name = "自定义快捷入口", Target = "https://example.com", Icon = "DS" });
        source.Settings.FavoriteShortcutIds.Add(source.Shortcuts[0].Id);
        source.Settings.CalendarModeEnabled = true; source.Settings.CalendarViewMode = "Quarter";
        source.Settings.WidgetTheme = "mint"; source.Settings.TextOpacityPercent = 75;
        source.QuickDraft = new() { Title = "快速记录草稿", Project = "未完成项目", Custom = true, Date = DateTime.Today.AddDays(3) };
        source.InlineDrafts[task.Id] = new() { Text = ["编辑草稿"] };
        source.ReminderInbox.Add(task.Id); source.DueReminderDeliveries[task.Id] = DateTime.Today;
        var reminderTask = new TodoTask { Title = "未确认提醒", DueDate = DateTime.Today };
        source.Tasks.Add(reminderTask); source.ReminderInbox.Add(reminderTask.Id);
        source.TaskActivities.Add(new() { TaskId = task.Id, Details = "历史也保留" });
        source.Normalize();
        Check(source.ReminderInbox.SequenceEqual(new[] { reminderTask.Id }), "Normalization must reconcile reminders after checklist completion.");
        var export = Path.Combine(directory, "complete-migration.json");
        AppDataStore.Export(source, export);
        var imported = AppDataStore.ReadBackup(export);
        Check(JsonSerializer.Serialize(source) == JsonSerializer.Serialize(imported), "Full export/import must round-trip every data field, including trash, history, drafts and preferences.");
        var store = new AppDataStore(Path.Combine(directory, "new-version.json"));
        using var runtime = new AppRuntime(store, false);
        runtime.State.Tasks.Add(new TodoTask { Title = "导入前的内容" });
        runtime.RestoreWorkspace(imported);
        Check(Field<ReminderCenterWindow?>(runtime, "_reminderCenter")?.IsVisible == true,
            "Import must immediately restore the pending reminder center, even when reminders were already delivered before the backup.");
        Check(JsonSerializer.Serialize(store.Load()) == JsonSerializer.Serialize(source), "Import into a new version must persist the entire workspace.");
        var backup = Directory.GetFiles(directory, "before-restore-*.json").Single();
        Check(AppDataStore.ReadBackup(backup).Tasks.Single().Title == "导入前的内容", "Import must preserve the previous workspace as a separate backup.");
    }

    private static void RunExtremeDateChecks(string directory)
    {
        var maxDate = DateTime.MaxValue.Date; // 9999-12-31
        var minDate = DateTime.MinValue.Date; // 0001-01-01
        var tasks = new[]
        {
            new TodoTask { Title = "最大日期截止", DueDate = maxDate },
            new TodoTask { Title = "最小日期截止", DueDate = minDate },
            new TodoTask { Title = "最大日期提醒回退", ReminderAt = maxDate },
            new TodoTask { Title = "最小日期开始回退", StartDate = minDate }
        };

        // ICS DTEND is exclusive; 9999-12-31 used to overflow DateTime.AddDays(1) and take the process down.
        Exception? icsFailure = null;
        string ics = string.Empty;
        try { ics = TaskExport.Calendar(tasks); }
        catch (Exception exception) { icsFailure = exception; }
        Check(icsFailure is null, $"ICS export must not throw on extreme dates: {icsFailure}");
        Check(ics.Contains("DTSTART;VALUE=DATE:99991231") && !ics.Contains("DTEND;VALUE=DATE:99991231"),
            "The maximum date must use the one-day default, not an invalid zero-length event.");
        Check(ics.Contains("DTSTART;VALUE=DATE:00010101") && ics.Contains("DTEND;VALUE=DATE:00010102"),
            "The minimum date must keep its ordinary exclusive next-day end.");
        Check(ics.Split("BEGIN:VEVENT").Length - 1 == tasks.Length && ics.TrimEnd().EndsWith("END:VCALENDAR"),
            "Every dated task must export exactly one well-formed event.");

        var csv = TaskExport.Csv(tasks);
        Check(csv.Contains("9999-12-31") && csv.Contains("0001-01-01"), "Extreme dates must survive CSV export.");

        // Formula injection: dangerous leading characters, including ones hidden behind whitespace.
        var injection = TaskExport.Csv(new[]
        {
            new TodoTask { Title = "=1+1", Project = "+cmd", Category = "-2+3", Notes = "@SUM(A1)" },
            new TodoTask { Title = "  =1+1", Project = "\t=1+1", Category = "\r=1+1" }
        });
        Check(injection.Contains("'=1+1") && injection.Contains("'+cmd") && injection.Contains("'-2+3") && injection.Contains("'@SUM(A1)"),
            "Formula-leading CSV cells must be neutralized with a leading apostrophe, even after whitespace.");
        Check(!injection.Contains("\"=\"") && !injection.Contains("\"+\"") && !injection.Contains("\"@\""),
            "No CSV cell may start with a raw formula trigger character.");

        // Calendar math must clamp rather than overflow at both ends of the supported range.
        foreach (var selected in new[] { maxDate, minDate })
        {
            foreach (var view in Enum.GetValues<CalendarView>())
            {
                var bounds = CalendarLayout.Range(selected, view);
                Check(bounds.Start <= bounds.End, $"{view} range must stay ordered at {selected:yyyy-MM-dd}.");
                Check(bounds.Start >= minDate && bounds.End <= maxDate, $"{view} range must stay inside the calendar at {selected:yyyy-MM-dd}.");
                var days = CalendarLayout.Days(selected, view);
                Check(days.All(day => day >= minDate && day <= maxDate), $"{view} grid days must stay inside the calendar at {selected:yyyy-MM-dd}.");
                Check(CalendarLayout.Move(selected, view, 1) >= minDate && CalendarLayout.Move(selected, view, -1) <= maxDate,
                    $"{view} navigation must clamp instead of overflowing at {selected:yyyy-MM-dd}.");
            }
        }

        var reminders = new AppState();
        foreach (var task in tasks) reminders.Tasks.Add(task);
        foreach (var task in reminders.Tasks)
        {
            Exception? reminderFailure = null;
            DateTime? due = null;
            try { due = ReminderSchedule.DueAt(task, reminders.Settings.Reminders); }
            catch (Exception exception) { reminderFailure = exception; }
            Check(reminderFailure is null, $"Schedule computation must not overflow on extreme dates: {reminderFailure}");
            Check(due is null || due.Value.Date >= minDate && due.Value.Date <= maxDate,
                "Extreme-dated reminders must resolve inside the supported calendar range.");
        }

        // The whole path must round-trip through the atomic store without dropping the extreme dates.
        var store = new AppDataStore(Path.Combine(directory, "extreme-dates.json"));
        var state = new AppState();
        foreach (var task in tasks) state.Tasks.Add(task.Clone());
        store.Save(state);
        var reloaded = store.Load();
        Check(reloaded.Tasks.Count == tasks.Length && reloaded.Tasks.All(task => TaskExport.DateOf(task) is { } date && (date == maxDate || date == minDate)),
            "Extreme dates must survive an atomic save/load round-trip.");
    }

    private static void RunAppearanceCacheChecks()
    {
        var application = Application.Current ?? throw new InvalidOperationException("A WPF Application is required.");
        static Color TextColor() => ((SolidColorBrush)Application.Current.Resources["TextBrush"]).Color;

        WidgetThemeCatalog.ApplyApplicationResources("ink", "ice", null);
        var ink = TextColor();
        WidgetThemeCatalog.ApplyApplicationResources("forest", "amber", null);
        var forest = TextColor();
        Check(ink != forest, "Switching theme must rebuild application resources rather than reuse the cached palette.");

        // Re-applying an identical palette must short-circuit. AppBackgroundBrush is normally replaced
        // on every call, so reference equality proves the rebuild was actually skipped.
        WidgetThemeCatalog.ApplyApplicationResources("forest", "amber", null);
        var background = application.Resources["AppBackgroundBrush"];
        WidgetThemeCatalog.ApplyApplicationResources("forest", "amber", null);
        Check(ReferenceEquals(application.Resources["AppBackgroundBrush"], background),
            "Re-applying an identical palette must short-circuit instead of rebuilding brushes.");
        Check(TextColor() == forest
            && ((SolidColorBrush)application.Resources["BorderBrush"]).Color == WidgetThemeCatalog.GetTheme("forest").Border,
            "Re-applying an unchanged palette must keep every brush correct.");

        // A different custom text colour must invalidate the cache even when the theme is unchanged.
        WidgetThemeCatalog.ApplyApplicationResources("forest", "custom", "#123456");
        Check(TextColor() == Color.FromRgb(0x12, 0x34, 0x56) && !ReferenceEquals(application.Resources["AppBackgroundBrush"], background),
            "A custom text colour must invalidate the appearance cache and rebuild the brushes.");

        WidgetThemeCatalog.ApplyApplicationResources("ink", "ice", null);
    }

    private static void RunReminderChecks(string directory)
    {
        var state=new AppState();var task=new TodoTask{Title="Due scheduling",DueDate=new DateTime(2026,9,8)};state.Tasks.Add(task);
        var before=new DateTime(2026,9,8,8,59,59);var after=before.AddSeconds(1);
        Check(!ReminderSchedule.NeedsDelivery(task,state,before)&&ReminderSchedule.NeedsDelivery(task,state,after),"Date reminders must honor configured local time.");
        state.DueReminderDeliveries[task.Id]=ReminderSchedule.DueAt(task,state.Settings.Reminders)!.Value;
        var store=new AppDataStore(Path.Combine(directory,"reminders.json"));store.Save(state);state=store.Load();task=state.Tasks[0];
        Check(!ReminderSchedule.NeedsDelivery(task,state,after.AddDays(1)),"Delivered reminders must not repeat after reload.");
        task.DueDate=task.DueDate!.Value.AddDays(1);Check(ReminderSchedule.NeedsDelivery(task,state,after.AddDays(1)),"Rescheduling must permit the new due reminder.");
        task.Status=TodoStatus.Completed;Check(!ReminderSchedule.NeedsDelivery(task,state,after.AddDays(1)),"Completed tasks must not alert.");
        task.Status=TodoStatus.NotStarted;state.Settings.Reminders.Enabled=false;Check(!ReminderSchedule.NeedsDelivery(task,state,after.AddDays(1)),"Disabled date reminders must not alert.");
        state.Settings.Reminders.Enabled=true;task.DueDate=null;Check(!ReminderSchedule.NeedsDelivery(task,state,after.AddDays(1)),"Undated tasks must not alert.");

        using var runtime = new AppRuntime(new AppDataStore(Path.Combine(directory, "early-snooze.json")), false);
        var early = new TodoTask { Title = "提前提醒", DueDate = DateTime.Today.AddDays(2), ReminderAt = DateTime.Now.AddMinutes(-2) };
        runtime.State.Tasks.Add(early);
        runtime.State.ReminderInbox.Add(early.Id);
        var deadline = ReminderSchedule.DueAt(early, runtime.State.Settings.Reminders)!.Value;
        runtime.SnoozeTaskUntil(early, DateTime.Now.AddMinutes(10));
        Check(ReminderSchedule.NeedsDelivery(early, runtime.State, deadline),
            "Snoozing an early reminder must not consume a later independent deadline alert.");
        runtime.SnoozeTaskUntil(early, deadline.AddHours(1));
        Check(!ReminderSchedule.NeedsDelivery(early, runtime.State, deadline),
            "A snooze that crosses the deadline must prevent an earlier duplicate alert.");
        var first = new TodoTask { Title = "已提醒", ReminderAt = DateTime.Now.AddMinutes(-1) };
        var second = new TodoTask { Title = "后续提醒" };
        runtime.State.Tasks.Add(first);
        runtime.State.Tasks.Add(second);
        Call(runtime, "CheckReminders");
        var center = Field<ReminderCenterWindow>(runtime, "_reminderCenter");
        Check(center.IsVisible && first.ReminderSent && runtime.State.ReminderInbox.SequenceEqual([first.Id]),
            "The first delivered reminder must be visible and recorded.");
        var firstLabel = Descendants(center).OfType<TextBlock>().Single(t => t.Text == first.Title);
        runtime.SaveAndRefresh();
        Check(Descendants(center).Contains(firstLabel), "Unrelated changes should preserve existing reminder controls.");
        second.ReminderAt = DateTime.Now.AddMinutes(-1);
        Call(runtime, "CheckReminders");
        Check(second.ReminderSent && Descendants(center).OfType<TextBlock>().Any(t => t.Text == second.Title)
            && runtime.State.ReminderInbox.SequenceEqual([first.Id, second.Id]), "New alerts must join an already open inbox exactly once.");
        runtime.DismissTaskReminder(first);
        runtime.ToggleTaskCompleted(second, true);
        Check(runtime.State.ReminderInbox.Count == 0 && !center.IsVisible, "The last reminder action must close the empty inbox.");
    }

    private static void RunUsabilityChecks(string directory)
    {
        var path=Path.Combine(directory,"usability.json");
        using var runtime=new AppRuntime(new AppDataStore(path),false);
        runtime.Initialize();
        var task=new TodoTask { Title="restore exact state", Status=TodoStatus.Blocked, Progress=45 };
        runtime.State.Tasks.Add(task);runtime.ToggleTaskCompleted(task,true);
        Check(new AppDataStore(path).Load().Tasks.Last().BeforeCompletion?.Progress==45,"Completion snapshot must survive persistence.");
        runtime.UndoCompletion();Check(task.Progress==45 && task.Status==TodoStatus.Blocked,"Undo must restore original progress and blocked status.");
        task.StepTotal=8;task.StepCurrent=3;task.Progress=38;task.Status=TodoStatus.InProgress;
        runtime.ToggleTaskCompleted(task,true);runtime.ToggleTaskCompleted(task,false);
        Check(task.StepCurrent==3 && task.StepTotal==8 && task.Progress==38,"Reopening must restore original steps rather than the penultimate step.");
        runtime.State.QuickDraft=new() { Title="unfinished", Custom=true, Date=DateTime.Today.AddDays(9) };
        runtime.State.InlineDrafts[task.Id]=new() { OriginalUpdatedAt=task.UpdatedAt, Text=["draft title"], Dates=["invalid pending date"] };
        runtime.PersistState();var reloaded=new AppDataStore(path).Load();
        Check(reloaded.QuickDraft.Title=="unfinished" && reloaded.QuickDraft.Date==DateTime.Today.AddDays(9) && reloaded.InlineDrafts[task.Id].Text[0]=="draft title","Drafts must be stored separately from task data and survive reload.");
        runtime.RestoreReadableAppearance();
        Check(runtime.State.InlineDrafts.ContainsKey(task.Id) && runtime.State.QuickDraft.Title=="unfinished" && runtime.State.Settings.TextOpacityPercent==100,"Resetting appearance must not discard drafts.");
        foreach(var theme in WidgetThemeCatalog.ThemeChoices)
        {
            var brush=WidgetThemeCatalog.CreateMetalBrush(theme.Palette,true);
            Check(brush.GradientStops.All(x=>x.Color.A==255),"Context-menu metal surfaces must remain opaque.");
            using var icon=AppIconFactory.CreateTrayIcon(theme.Palette,System.Windows.Media.Color.FromRgb(36,52,75));
            Check(icon.Width==32 && icon.Height==32,"Tray icons must render at the expected resolution for every theme.");
        }
    }

    private static void RunModelChecks(string directory)
    {
        var date = new DateTime(2032, 2, 3, 17, 45, 0);
        var task = new TodoTask
        {
            Title = "original", Project = "project", Category = "category", Notes = "unchanged notes",
            StartDate = date.Date, DueDate = date.Date.AddDays(1), ReminderAt = date, ReminderSent = true,
            StepTotal = 4, StepCurrent = 2, Progress = 50, Status = TodoStatus.InProgress,
            Priority = TodoPriority.High, ShowOnWidget = false, CreatedAt = date.AddDays(-2), UpdatedAt = date.AddDays(-1)
        };
        var notifications = 0;
        task.PropertyChanged += (_, _) => notifications++;
        (string Title, string Current, string Total, DateTime? Start, DateTime? Due, string Property)[] invalid =
        [
            (" \t ", "2", "4", date, date, nameof(TodoTask.Title)),
            ("changed", "2", "4", date.AddDays(1), date, nameof(TodoTask.DueDate)),
            ("changed", "", "4", date, date, nameof(TodoTask.StepTotal)),
            ("changed", "1", "", date, date, nameof(TodoTask.StepTotal)),
            ("changed", "bad", "4", date, date, nameof(TodoTask.StepTotal)),
            ("changed", "1", "1.5", date, date, nameof(TodoTask.StepTotal)),
            ("changed", "-1", "4", date, date, nameof(TodoTask.StepTotal)),
            ("changed", "0", "-1", date, date, nameof(TodoTask.StepTotal)),
            ("changed", "1", "100", date, date, nameof(TodoTask.StepTotal)),
            ("changed", "5", "4", date, date, nameof(TodoTask.StepTotal)),
            ("changed", "1", "0", date, date, nameof(TodoTask.StepTotal)),
            ("changed", "1", "2147483648", date, date, nameof(TodoTask.StepTotal))
        ];
        foreach (var edit in invalid)
        {
            var before = JsonSerializer.Serialize(task);
            Check(!task.TryApplyEdit(edit.Title, edit.Current, edit.Total, edit.Start, edit.Due,
                TodoStatus.Completed, 99, true, out var error), $"Invalid {edit.Property} edit was accepted.");
            Check(error.PropertyName == edit.Property && !string.IsNullOrWhiteSpace(error.Message), "Incorrect edit validation error.");
            Check(JsonSerializer.Serialize(task) == before && notifications == 0, "Rejected edit mutated the task or raised notifications.");
        }

        Check(task.TryApplyEdit(" completed ", "2", "6", date, date.AddDays(1), TodoStatus.Completed, 20, true, out _), "Completion edit failed.");
        Check(task.IsCompleted && task.StepCurrent == 6 && task.StepTotal == 6 && task.Progress == 100,
            "Explicit completion must finish even a newly enlarged step total.");
        Check(task.Title == "completed" && task.StartDate == date.Date && task.DueDate == date.Date.AddDays(1), "Edit normalization failed.");
        Check(task.TryApplyEdit(task.Title, "3", "6", date, date, TodoStatus.Completed, 100, false, out _)
            && task.Status == TodoStatus.InProgress && task.StepCurrent == 3 && task.Progress == 50, "Reduced steps must reopen unchanged Completed status.");
        Check(task.TryApplyEdit(task.Title, "6", "6", date, date, TodoStatus.InProgress, 10, false, out _)
            && task.IsCompleted && task.Progress == 100, "Finishing all steps must complete the task.");

        var repaired = new TodoTask
        {
            Title = " trimmed ", Project = " project ", Category = " category ", Status = TodoStatus.Completed,
            StepTotal = 3, StepCurrent = 1, Progress = 90, StartDate = date, DueDate = date.AddDays(1)
        };
        repaired.Normalize();
        Check(repaired.Status == TodoStatus.InProgress && repaired.Progress == 33 && repaired.StepCurrent == 1
            && repaired.Title == "trimmed" && repaired.Project == "project" && repaired.Category == "category"
            && repaired.StartDate == date.Date && repaired.DueDate == date.Date.AddDays(1), "Normalize must repair inconsistent partial completion.");
        var unstepped = new TodoTask { Title = "no steps", StepCurrent = 12, Progress = -20 };
        unstepped.Normalize();
        Check(unstepped.StepCurrent == 0 && unstepped.Progress == 0, "Unstepped normalization failed.");
        Check(unstepped.TryApplyEdit(unstepped.Title, "0", "0", null, null, TodoStatus.Completed, 0, true, out _)
            && unstepped.IsCompleted && unstepped.Progress == 100, "Unstepped completion failed.");
        Check(unstepped.TryApplyEdit(unstepped.Title, "0", "0", null, null, TodoStatus.NotStarted, 30, false, out _)
            && unstepped.Status == TodoStatus.InProgress && unstepped.Progress == 30
            && unstepped.StartDate is null && unstepped.DueDate is null, "Unstepped reopening or optional dates failed.");
        var clamped = new TodoTask { Title = "clamped", StepTotal = 1000, StepCurrent = 1000, Progress = 1000 };
        clamped.Normalize();
        Check(clamped.StepTotal == 99 && clamped.StepCurrent == 99 && clamped.Progress == 100 && clamped.IsCompleted, "Step bounds failed.");

        var state = new AppState { Tasks = [task, repaired, unstepped, clamped] };
        state.Normalize();
        var normalized = JsonSerializer.Serialize(state);
        state.Normalize();
        Check(JsonSerializer.Serialize(state) == normalized, "Normalization is not idempotent.");
        var store = new AppDataStore(Path.Combine(directory, "model.json"));
        store.Save(state);
        Check(File.Exists(store.DataFilePath), "Model fixture was not saved.");
        Check(JsonSerializer.Serialize(store.Load()) == normalized && store.LastLoadWarning is null,
            "Native JSON roundtrip changed normalized tasks, IDs, dates, reminders or metadata.");
    }

    private static void RunPersistenceChecks(string directory)
    {
        var path = Path.Combine(directory, "persistence.json");
        var store = new AppDataStore(path);
        Check(store.Load().Tasks.Count == 0, "An explicit new data path must start empty, without importing personal data.");
        var state = new AppState { Tasks = [new TodoTask { Title = "preserved" }] };
        store.Save(state);
        var original = File.ReadAllText(path);
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try
            {
                store.Load();
                throw new InvalidOperationException("Locked data must not become an empty workspace.");
            }
            catch (IOException) { }
        }
        Check(File.ReadAllText(path) == original, "Loading locked data changed the original.");

        using (var runtime = new AppRuntime(store, listenForActivation: false))
        {
            runtime.State.Tasks.Add(new TodoTask { Title = "retained in memory" });
            var changes = 0;
            runtime.SaveStatusChanged += (_, _) => changes++;
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(!runtime.TrySavePendingChanges() && runtime.HasUnsavedChanges && !string.IsNullOrWhiteSpace(runtime.LastSaveError),
                    "A failed atomic replace must report unsaved changes without throwing.");
                runtime.State.Tasks[0].Title = "latest draft";
                runtime.SaveAndRefresh();
                Check(File.ReadAllText(path) == original && runtime.State.Tasks[0].Title == "latest draft"
                    && Field<DispatcherTimer>(runtime, "_saveRetryTimer").IsEnabled,
                    "Failed saves must preserve both the disk original and pending in-memory edits, and schedule retries.");
                Check(!Directory.EnumerateFiles(directory, "*.tmp").Any(), "Failed saves leaked temporary files.");
            }
            Check(runtime.PersistState() && !runtime.HasUnsavedChanges && runtime.LastSaveError is null
                && !Field<DispatcherTimer>(runtime, "_saveRetryTimer").IsEnabled && changes >= 2
                && store.Load().Tasks.Single().Title == "latest draft", "Retry did not persist the latest edit and clear the warning. " + runtime.LastSaveError);
        }

        foreach (var malformed in new[] { "{broken", "null", "{\"tasks\":[null]}" })
        {
            File.WriteAllText(path, malformed);
            var backupsBefore = Directory.GetFiles(directory, "*.unreadable-*.json").ToHashSet();
            Check(store.Load().Tasks.Count == 0 && store.LastLoadWarning is not null, "Malformed data must produce a recovery warning.");
            var backup = Directory.GetFiles(directory, "*.unreadable-*.json").Single(file => !backupsBefore.Contains(file));
            Check(File.ReadAllText(backup) == malformed && File.ReadAllText(path) == malformed,
                "Recovery must preserve exact original bytes before returning an empty workspace.");
            store.Save(state);
            Check(store.Load().Tasks.Single().Title == "preserved" && store.LastLoadWarning is null,
                "A recovered workspace should save and reload normally.");
        }

        // The original fits NTFS's component limit; its recovery filename cannot, forcing backup failure.
        var longPath = Path.Combine(directory, new string('x', 215) + ".json");
        File.WriteAllText(longPath, "{broken");
        try
        {
            new AppDataStore(longPath).Load();
            throw new InvalidOperationException("Backup failure must stop recovery rather than allow an empty workspace to overwrite data.");
        }
        catch (IOException) { }
        Check(File.ReadAllText(longPath) == "{broken", "Backup failure altered the original data.");
    }

    private static void RunBackgroundSaveChecks(string directory)
    {
        var store = new AppDataStore(Path.Combine(directory, "background-save.json"));
        using var runtime = new AppRuntime(store, listenForActivation: false);
        runtime.State.Tasks.Add(new TodoTask { Title = "original" });
        Check(runtime.PersistState(), "Background save setup failed.");
        var retry = Field<DispatcherTimer>(runtime, "_saveRetryTimer");
        var dispatcher = Dispatcher.CurrentDispatcher;
        var reportedOnUi = true;
        runtime.SaveStatusChanged += (_, _) => reportedOnUi &= dispatcher.CheckAccess();

        void WaitForWriter()
        {
            // Simulate a synchronous save/exit on the STA. The writer cannot require a UI callback to finish.
            var writer = Field<System.Threading.Tasks.Task>(runtime, "_backgroundSaveTask");
            var finished = writer.Wait(TimeSpan.FromSeconds(5));
            if (!finished) DrainDispatcher();
            Check(finished, "Background disk I/O waited for a blocked UI dispatcher.");
        }

        using (var locked = new FileStream(store.DataFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            runtime.PersistWidgetPosition(110, 220, background: true);
            WaitForWriter();
            DrainDispatcher();
            Check(runtime.HasUnsavedChanges && retry.IsEnabled, "Background failures must schedule a visible retry.");
        }
        runtime.PersistWidgetPosition(120, 230, background: true);
        WaitForWriter();
        using (var locked = new FileStream(store.DataFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            runtime.State.Tasks[0].Title = "pending";
            Check(!runtime.PersistState(), "A failed explicit save must remain pending.");
            DrainDispatcher();
            Check(runtime.HasUnsavedChanges && retry.IsEnabled, "A stale background success suppressed a newer failure.");
            runtime.PersistStateBackground();
            WaitForWriter();
        }
        runtime.State.Tasks[0].Title = "latest";
        Check(runtime.TrySavePendingChanges(), "Explicit save after unlocking failed.");
        DrainDispatcher();
        Check(!runtime.HasUnsavedChanges && !retry.IsEnabled && reportedOnUi && store.Load().Tasks.Single().Title == "latest",
            "A late failure must not replace the latest save result or notify controls from a worker thread.");

        for (var i = 0; i < 12; i++) runtime.PersistWidgetPosition(200 + i, 310 + i, background: true);
        WaitForWriter();
        DrainDispatcher();
        var saved = store.Load();
        Check(saved.Settings.WidgetLeft == 211 && saved.Settings.WidgetTop == 321 && saved.Tasks.Single().Title == "latest",
            "A burst of position saves must leave the newest complete snapshot on disk.");
    }

    private static void RunUiChecks(string directory)
    {
        var application = Application.Current;
        var shutdownMode = application.ShutdownMode;
        var originalMainWindow = application.MainWindow;
        var runtime = new AppRuntime(new AppDataStore(Path.Combine(directory, "ui.json")), listenForActivation: false);
        application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            Check(!Field<DispatcherTimer>(runtime, "_reminderTimer").IsEnabled && Field<object?>(runtime, "_trayIcon") is null,
                "Isolated runtime must not start reminders or create a tray icon.");
            var today = DateTime.Today;
            var target = new TodoTask { Title = "inline target", Project = "alpha", Category = "work", DueDate = today,
                StepTotal = 4, StepCurrent = 2, Progress = 50, Status = TodoStatus.InProgress };
            var completed = new TodoTask { Title = "completed today", DueDate = today, Status = TodoStatus.Completed };
            runtime.State.Tasks =
            [
                target, completed,
                new TodoTask { Title = "starts today", StartDate = today, DueDate = today.AddDays(2) },
                new TodoTask { Title = "reminder today", ReminderAt = today.AddHours(12) },
                new TodoTask { Title = "overdue", DueDate = today.AddDays(-1) },
                new TodoTask { Title = "completed yesterday", DueDate = today.AddDays(-1), Status = TodoStatus.Completed, CompletedAt = today.AddDays(-1) },
                new TodoTask { Title = "future", StartDate = today.AddDays(1), DueDate = today.AddDays(2) },
                new TodoTask { Title = "undated", Category = "other", Project = "other" }
            ];
            runtime.State.Settings.WidgetAlwaysOnTop = false;
            runtime.State.Settings.StartWithWindows = false;
            var main = new MainWindow(runtime) { Topmost = false };
            var widget = new FloatingWidgetWindow(runtime) { Topmost = false };
            runtime.AttachWindows(main, widget);
            main.Show();
            widget.Show();
            DrainDispatcher();
            var grid = Named<DataGrid>(main, "TaskGrid");
            var previousItems = grid.ItemsSource;
            main.Hide();
            var backgroundTask = new TodoTask { Title = "hidden management update", DueDate = today };
            runtime.State.Tasks.Add(backgroundTask);
            runtime.SaveAndRefresh();
            Check(ReferenceEquals(previousItems, grid.ItemsSource), "A hidden workbench should defer refreshing its lists.");
            main.Show();
            DrainDispatcher();
            Check(grid.Items.Contains(backgroundTask), "Showing the workbench must pick up changes made while hidden.");
            runtime.State.Tasks.Remove(backgroundTask);
            runtime.SaveAndRefresh();
            Check(main.WindowStyle == WindowStyle.None && main.AllowsTransparency, "Management window must use a transparent themed titlebar.");
            var windowCount = application.Windows.Count;
            runtime.ShowTaskCalendar(); DrainDispatcher();
            Check(application.Windows.Count == windowCount && runtime.State.Settings.CalendarModeEnabled, "Calendar entry must switch the existing widget without opening a second window.");
            widget.SetCalendarMode(false, CalendarView.Day);
            var dialogVerified = false;
            var dismissTestDialog = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            dismissTestDialog.Tick += (_, _) =>
            {
                var dialog = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.Title == "Theme regression confirmation");
                if (dialog is null) return;
                dialogVerified = dialog.WindowStyle == WindowStyle.None && dialog.AllowsTransparency;
                dismissTestDialog.Stop(); dialog.Close();
            };
            dismissTestDialog.Start();
            try { Check(ThemedMessageBox.Show(main, "Themed confirmation", "Theme regression confirmation", MessageBoxButton.YesNo) == MessageBoxResult.No, "Closing a confirmation must cancel safely."); }
            finally { dismissTestDialog.Stop(); }
            Check(dialogVerified, "Confirmation must use the shared transparent shell.");
            for (var i = 0; i < 12; i++)
            {
                var shortcut = new QuickShortcut { Name = "Shortcut " + i, Icon = i % 2 == 0 ? "DS" : "🌐", Target = "https://example.com" };
                runtime.State.Shortcuts.Add(shortcut);
                runtime.PinShortcut(shortcut);
            }
            DrainDispatcher();
            Check(runtime.State.Settings.FavoriteShortcutIds.Count == 12, "All pinned shortcuts must survive beyond four items.");
            Check(new AppDataStore(runtime.DataFilePath).Load().Settings.FavoriteShortcutIds.Count == 12, "Overflow favorites must survive reload.");
            var shortcutScroll = Named<ScrollViewer>(widget, "FavoriteShortcutScroll");
            Check(shortcutScroll.ScrollableWidth > 0, "Toolbar shortcut overflow must be scrollable.");
            Check(Named<Button>(widget, "PreviousShortcutButton").Visibility == Visibility.Visible && Named<Button>(widget, "NextShortcutButton").Visibility == Visibility.Visible, "Overflow must show navigation arrows.");
            shortcutScroll.ScrollToRightEnd(); DrainDispatcher();
            Check(shortcutScroll.HorizontalOffset > 0, "Toolbar must reach shortcuts beyond the first row.");
            var shortcutPanel = Named<StackPanel>(widget, "FavoriteShortcutPanel");
            var retainedShortcuts = shortcutPanel.Children.Cast<UIElement>().ToArray();
            var retainedOffset = shortcutScroll.HorizontalOffset;
            runtime.ToggleTaskCompleted(target, true); runtime.ToggleTaskCompleted(target, false); DrainDispatcher();
            Check(retainedShortcuts.SequenceEqual(shortcutPanel.Children.Cast<UIElement>()) && Math.Abs(shortcutScroll.HorizontalOffset - retainedOffset) < 0.5,
                "Task changes must retain shortcut controls and their scroll position.");
            var renamedShortcut = runtime.State.Shortcuts[0];
            renamedShortcut.Name = "更新后的快捷名称"; runtime.SaveAndRefresh(); DrainDispatcher();
            Check(shortcutPanel.Children.OfType<Button>().Any(b => ReferenceEquals(b.Tag, renamedShortcut) && b.ToolTip.ToString()!.Contains(renamedShortcut.Name)),
                "Shortcut cache must invalidate when a shortcut is edited.");
            var originalWidth = widget.ActualWidth;
            BorderResize.Resize(widget, "SE", 80, 60); DrainDispatcher();
            Check(widget.ActualWidth > originalWidth && widget.SizeToContent == SizeToContent.Manual, "Widget edges must resize the window.");
            BorderResize.Resize(widget, "SE", -10000, -10000); DrainDispatcher();
            Check(widget.ActualWidth >= widget.MinWidth && widget.ActualHeight >= widget.MinHeight, "Resize must honor minimum dimensions.");
            widget.Width = originalWidth; widget.SizeToContent = SizeToContent.Height; DrainDispatcher();
            var favorites = runtime.State.Settings.FavoriteShortcutIds.ToList();
            runtime.State.Settings.FavoriteShortcutIds = favorites.Take(1).ToList(); runtime.SaveAndRefresh(); DrainDispatcher();
            Check(Named<Button>(widget, "PreviousShortcutButton").Visibility == Visibility.Collapsed && Named<Button>(widget, "NextShortcutButton").Visibility == Visibility.Collapsed && shortcutScroll.HorizontalOffset == 0, "Fitting shortcuts must hide both arrows and reset scrolling.");
            runtime.State.Settings.FavoriteShortcutIds = favorites; runtime.SaveAndRefresh(); DrainDispatcher();
            Named<Button>(widget, "SettingsButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); DrainDispatcher();
            var settingsPanel = Named<Border>(widget, "SettingsPanel");
            var listScroll = Named<ScrollViewer>(widget, "TaskListScroll");
            Check(settingsPanel.TranslatePoint(new Point(), widget).X >= listScroll.TranslatePoint(new Point(listScroll.ActualWidth, 0), widget).X, "Settings must be on the right of the task area without overlap.");
            Check(listScroll.ActualWidth >= 340 && settingsPanel.ActualWidth >= 240, "Side-by-side settings must keep both panes readable.");
            widget.SetCalendarMode(true, CalendarView.Month);
            Check(settingsPanel.Visibility == Visibility.Visible && Named<StackPanel>(widget, "CalendarPanel").Visibility == Visibility.Visible, "Calendar must remain visible alongside settings.");
            Named<Button>(widget, "SettingsButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); DrainDispatcher();
            Check(Math.Abs(widget.Width - originalWidth) < 0.5 && settingsPanel.Visibility == Visibility.Collapsed, "Closing settings must restore the original compact width.");
            widget.SetCalendarMode(false, CalendarView.Day);
            foreach (var theme in WidgetThemeCatalog.ThemeChoices)
            {
                var brush = (LinearGradientBrush)typeof(StickyNoteWindow).GetMethod("CreateGlassNoteBrush", BindingFlags.Static | BindingFlags.NonPublic)!
                    .Invoke(null, new object[] { Colors.Black, WidgetThemeCatalog.GetTheme(theme.Key) })!;
                Check(brush.GradientStops.All(stop => (stop.Color.R + stop.Color.G + stop.Color.B) / 3.0 > 180), "Note themes must stay light even with a dark accent.");
            }
            runtime.SaveAndRefresh();
            using (var locked = new FileStream(runtime.DataFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(!runtime.PersistState()
                    && Named<StackPanel>(main, "SaveWarningPanel").Visibility == Visibility.Visible
                    && Named<Border>(widget, "SaveWarningPanel").Visibility == Visibility.Visible,
                    "Save failure must remain visible in both task windows.");
            }
            Check(runtime.PersistState()
                && Named<StackPanel>(main, "SaveWarningPanel").Visibility == Visibility.Collapsed
                && Named<Border>(widget, "SaveWarningPanel").Visibility == Visibility.Collapsed,
                "Successful retry must clear both save warnings.");
            var todayTasks = runtime.State.Tasks.Take(5).ToHashSet();
            foreach (var finish in new[] { false, true, false })
            {
                runtime.ToggleTaskCompleted(target, finish);
                runtime.SaveAndRefresh();
                DrainDispatcher();
                Check(grid.Items.Cast<TodoTask>().ToHashSet().SetEquals(todayTasks), "Today membership must retain today's completed tasks, not old completions or undated tasks.");
                var percentage = finish ? 40 : 20;
                Check(Named<ProgressBar>(main, "TodayProgressBar").Value == percentage
                    && Named<TextBlock>(main, "TodayProgressText").Text == $"{percentage}%"
                    && System.Text.RegularExpressions.Regex.Matches(Named<TextBlock>(main, "TodaySummaryText").Text, @"\d+")
                        .Select(match => int.Parse(match.Value, CultureInfo.InvariantCulture)).SequenceEqual(new[] { 5, finish ? 2 : 1, 1 }),
                    "Today task, completed, overdue or percentage statistics are incorrect.");
            }
            foreach (var selected in new[] { target, completed })
            {
                Named<TextBox>(main, "SearchBox").Text = "no matching task";
                Named<ComboBox>(main, "CategoryFilter").SelectedItem = "other";
                Named<ComboBox>(main, "ProjectFilter").SelectedItem = "other";
                Check(grid.Items.Count == 0, "Conflicting selection filters were not applied.");
                main.SelectTask(selected.Id);
                Check(Named<TextBox>(main, "SearchBox").Text == string.Empty
                    && Named<ComboBox>(main, "CategoryFilter").SelectedIndex == 0
                    && Named<ComboBox>(main, "ProjectFilter").SelectedIndex == 0
                    && Field<string>(main, "_currentView") == (selected.IsCompleted ? "completed" : "all")
                    && ReferenceEquals(grid.SelectedItem, selected) && grid.Items.Contains(selected), "SelectTask must clear every filter and select the appropriate view.");
            }
            main.SelectTask(target.Id);
            Call(widget, "BeginInlineEdit", target);
            DrainDispatcher();
            var editor = Field<Border>(widget, "_inlineTaskEditor");
            var taskPanel = Named<StackPanel>(widget, "TaskPanel");
            var controls = Descendants(editor).OfType<Control>().ToArray();
            var boxes = controls.OfType<TextBox>().ToArray();
            Check(boxes.Length == 6, "Expected the six inline text fields.");
            widget.Activate();
            Check(boxes[0].Focus(), "UI checks require an interactive desktop where the inline title can receive focus.");
            for (var index = 0; index < boxes.Length; index++)
            {
                boxes[index].Text = $"draft {index} pending";
                boxes[index].Select(2, 5);
            }
            var unloads = 0;
            editor.Unloaded += (_, _) => unloads++;
            var beforeDraft = JsonSerializer.Serialize(target);
            var taskRow = taskPanel.Children.OfType<Border>().Single(item => item.Tag is TodoTask { Title: "starts today" });
            var rowTexts = Descendants(taskRow).OfType<TextBlock>().ToArray();
            var labels = Descendants(editor).OfType<TextBlock>().ToArray();
            var datePicker = controls.OfType<DatePicker>().First();
            (FrameworkElement Element, DependencyProperty Property, string Key, bool Text, double Strength)[] brushChecks =
            [
                (rowTexts.Single(text => text.Text == "starts today"), TextBlock.ForegroundProperty, "TaskTextBrush", true, 1),
                (rowTexts.Last(), TextBlock.ForegroundProperty, "TaskMutedTextBrush", true, 1),
                (labels.First(), TextBlock.ForegroundProperty, "TextBrush", true, 1),
                (labels.Single(text => text.Text == "标题"), TextBlock.ForegroundProperty, "MutedTextBrush", true, 1),
                (labels.Single(text => text.Text == $"{target.Progress}%"), TextBlock.ForegroundProperty, "AccentBrush", true, 1),
                (boxes[0], Control.ForegroundProperty, "TextBrush", true, 1),
                (boxes[0], Control.BackgroundProperty, "WidgetFieldBrush", false, 1),
                (controls.OfType<CheckBox>().Single(), Control.ForegroundProperty, "TextBrush", true, 1),
                (controls.OfType<Button>().First(), Control.ForegroundProperty, "MutedTextBrush", true, 1),
                (controls.OfType<Button>().Last(), Control.ForegroundProperty, "WidgetDarkTextBrush", true, 1),
                (datePicker, Control.ForegroundProperty, "DateTextBrush", true, 1),
                (datePicker, Control.BackgroundProperty, "DateSurfaceBrush", false, 1),
                (editor, Border.BackgroundProperty, "WidgetEditorBrush", false, 1),
                (editor, Border.BorderBrushProperty, "WidgetBorderBrush", false, 1),
                (taskRow, Border.BackgroundProperty, "WidgetTaskBrush", false, 1)
            ];
            var resourceColors = brushChecks.Select(item => item.Key).Distinct()
                .ToDictionary(key => key, key => ((SolidColorBrush)widget.FindResource(key)).Color);
            var appColors = new[] { "TextBrush", "MutedTextBrush", "AccentBrush", "DateTextBrush", "DateSurfaceBrush" }
                .ToDictionary(key => key, key => ((SolidColorBrush)application.Resources[key]).Color);
            Check(appColors.Values.All(color => color.A == 255), "Application text, accent and date resources must remain opaque.");
            var errorColor = Color.FromRgb(177, 49, 65);
            var errorBrush = (SolidColorBrush)Call(widget, "TextOpacityBrush", errorColor)!;
            var errorLabel = labels.Single(text => ReferenceEquals(text.Foreground, errorBrush));
            foreach (var (textOpacity, contentOpacity, replace) in new[] { (40, 30, false), (40, 30, true), (100, 100, false), (40, 30, false) })
            {
                Named<Slider>(widget, "TextOpacitySlider").Value = textOpacity;
                Named<Slider>(widget, "ContentOpacitySlider").Value = contentOpacity;
                var expectedColors = brushChecks.DistinctBy(item => item.Key).ToDictionary(item => item.Key, item =>
                {
                    var color = resourceColors[item.Key];
                    if (replace) color = Color.FromRgb((byte)(255 - color.R), (byte)(255 - color.G), (byte)(255 - color.B));
                    color.A = (byte)Math.Round(255 * (item.Text ? textOpacity : contentOpacity) / 100.0 * item.Strength);
                    return color;
                });
                if (replace)
                {
                    // Exercise replacement with different RGB values, without freezing or rebuilding controls.
                    foreach (var (key, color) in expectedColors) widget.Resources[key] = new SolidColorBrush(color);
                }
                DrainDispatcher();
                foreach (var item in brushChecks)
                {
                    var displayed = item.Element.GetValue(item.Property) as SolidColorBrush;
                    Check(displayed is not null && displayed.Color == expectedColors[item.Key] && displayed.Opacity == 1
                        && ((SolidColorBrush)widget.FindResource(item.Key)).Color == expectedColors[item.Key],
                        $"Live {item.Element.GetType().Name}.{item.Property.Name} must dynamically resolve {item.Key}: expected {expectedColors[item.Key]}, displayed {displayed?.Color}, replacement: {replace}.");
                }
                Check(ReferenceEquals(Call(widget, "TextOpacityBrush", errorColor), errorBrush)
                    && errorLabel.Foreground is SolidColorBrush displayedError
                    && displayedError.Color == Color.FromArgb((byte)Math.Round(255 * textOpacity / 100.0), errorColor.R, errorColor.G, errorColor.B)
                    && displayedError.Opacity == 1, "The retained error label must display the opacity-adjusted cached fixed-color brush.");
                Check(appColors.All(item => application.Resources[item.Key] is SolidColorBrush brush
                        && brush.Color == item.Value && brush.Opacity == 1 && !ReferenceEquals(brush, widget.FindResource(item.Key)))
                    && Named<Grid>(widget, "ContentLayer").Opacity == 1, "Widget opacity or local resource replacement leaked into application resources or faded the entire content layer.");
                Check(ReferenceEquals(Field<Border>(widget, "_inlineTaskEditor"), editor) && taskPanel.Children.Contains(taskRow)
                    && controls.SequenceEqual(Descendants(editor).OfType<Control>()) && unloads == 0,
                    "Live visual changes must not recreate rows or detach the inline draft.");
            }
            foreach (var view in new[] { "all", "undated" })
            {
                runtime.State.Settings.WidgetView = view;
                runtime.State.Settings.TaskSort = "title";
                runtime.SaveAndRefresh();
                DrainDispatcher();
                Check(ReferenceEquals(Field<Border>(widget, "_inlineTaskEditor"), editor) && taskPanel.Children.Contains(editor)
                    && controls.SequenceEqual(Descendants(editor).OfType<Control>()) && unloads == 0, "StateChanged/filtering detached or recreated the inline editor.");
                Check(boxes.Select((box, index) => box.Text == $"draft {index} pending" && box.SelectionStart == 2 && box.SelectionLength == 5).All(value => value)
                    && boxes[0].IsKeyboardFocused && JsonSerializer.Serialize(target) == beforeDraft, "Refresh lost draft text, selection or focus, or wrote an unfinished edit into the model.");
                Check(view != "undated" || taskPanel.Children.OfType<Border>().All(row => ReferenceEquals(row, editor) || row.Tag is TodoTask { DueDate: null }),
                    "The undated filter must exclude dated rows other than the retained draft.");
            }
            target.Status = TodoStatus.Completed;
            target.UpdatedAt = target.UpdatedAt.AddSeconds(1);
            runtime.SaveAndRefresh();
            controls.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(target.IsCompleted && target.Title == "inline target"
                && ReferenceEquals(Field<Border>(widget, "_inlineTaskEditor"), editor)
                && Descendants(editor).OfType<TextBlock>().Any(text => text.Visibility == Visibility.Visible && text.Text.Contains("其他窗口", StringComparison.Ordinal)),
                "A retained draft must not overwrite newer task changes from another window.");
            runtime.State.Tasks.Remove(target); // Avoid DeleteTask's interactive confirmation dialog.
            runtime.SaveAndRefresh();
            DrainDispatcher();
            Check(Field<Border?>(widget, "_inlineTaskEditor") is null && Field<Guid?>(widget, "_editingTaskId") is null
                && !taskPanel.Children.Contains(editor) && !grid.Items.Contains(target), "Deleting the edited task must remove its editor and selection.");
            controls.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!runtime.State.Tasks.Any(task => task.Id == target.Id), "A stale editor save resurrected a deleted task.");

            foreach (var (chip, offset) in new (string, int?)[] { ("QuickDueToday", 0), ("QuickDueTomorrow", 1), ("QuickDueNone", null) })
            {
                Call(widget, "ToggleQuickAdd_Click", widget, new RoutedEventArgs(Button.ClickEvent));
                DrainDispatcher();
                Named<Button>(widget, chip).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Named<TextBox>(widget, "QuickTitleBox").Text = $" capture {chip} ";
                Named<TextBox>(widget, "QuickProjectBox").Text = " capture project ";
                runtime.SaveAndRefresh();
                Check(Field<int?>(widget, "_quickDueDays") == offset, "Quick capture must retain a relative day choice across refreshes.");
                var count = runtime.State.Tasks.Count;
                var submissionDay = DateTime.Today;
                Call(widget, "SaveQuickTask");
                var captured = runtime.State.Tasks.Last();
                Check(runtime.State.Tasks.Count == count + 1 && captured.Title == $"capture {chip}" && captured.Project == "capture project"
                    && (offset.HasValue ? captured.DueDate == submissionDay.AddDays(offset.Value) || captured.DueDate == DateTime.Today.AddDays(offset.Value) : captured.DueDate is null),
                    "Quick capture must resolve today/tomorrow/no date at submission and trim its input.");
                Check(Named<TextBox>(widget, "QuickTitleBox").Text.Length == 0 && Named<TextBox>(widget, "QuickProjectBox").Text.Length == 0
                    && Named<Border>(widget, "QuickPanel").Visibility == Visibility.Collapsed, "Successful quick capture must clear and close its draft.");
            }
            Named<Button>(widget, "QuickDueCustom").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var quickDate = Named<DatePicker>(widget, "QuickDueDatePicker");
            quickDate.IsDropDownOpen = false;
            Named<TextBox>(widget, "QuickTitleBox").Text = "custom deadline";
            var beforeCustom = runtime.State.Tasks.Count;
            Call(widget, "SaveQuickTask");
            Check(runtime.State.Tasks.Count == beforeCustom && Named<TextBlock>(widget, "QuickDateError").Visibility == Visibility.Visible,
                "An empty custom deadline must not silently create an undated task.");
            var customDate = DateTime.Today.AddDays(9);
            quickDate.SelectedDate = customDate;
            runtime.SaveAndRefresh();
            Call(widget, "SaveQuickTask");
            Check(runtime.State.Tasks.Last().Title == "custom deadline" && runtime.State.Tasks.Last().DueDate == customDate,
                "Custom date must survive refresh and persist on quick capture.");
            Named<Button>(widget, "QuickDueNone").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(quickDate.SelectedDate is null && !Field<bool>(widget, "_quickCustomDue"), "No deadline must clear the visible date and custom mode.");
            Named<Button>(widget, "AddShortcutButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Named<Border>(widget, "ShortcutsPanel").Visibility == Visibility.Visible
                && Named<Border>(widget, "SettingsPanel").Visibility == Visibility.Collapsed,
                "The toolbar shortcut entry must open the unified shortcuts panel.");
            runtime.State.Settings.BackgroundOpacityPercent = 0;
            runtime.State.Settings.ContentOpacityPercent = 0;
            runtime.State.Settings.TextOpacityPercent = 20;
            runtime.State.Settings.WidgetLocked = false;
            runtime.SaveAndRefresh();
            var grip = Named<System.Windows.Controls.Primitives.Thumb>(widget, "DragGrip");
            grip.ApplyTemplate();
            Check(grip.Template.FindName("GripSurface", grip) is Border { Background: SolidColorBrush gripBrush } && gripBrush.Color.A == 255,
                "The drag grip must remain opaque when the entire widget is transparent.");
            var left = widget.Left; var top = widget.Top;
            grip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(12, 8) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
            Check(widget.Left == left + 12 && widget.Top == top + 8, "Dragging the grip must move the widget.");
            runtime.State.Settings.WidgetLocked = true;
            grip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(12, 8) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
            Check(widget.Left == left + 12 && widget.Top == top + 8, "The drag grip must honor the locked position.");
            runtime.State.Settings.WidgetLocked = false;
            grip.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(12, 8, false) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragCompletedEvent });
            var persistedPosition = new AppDataStore(runtime.DataFilePath).Load().Settings;
            Check(persistedPosition.WidgetLeft == widget.Left && persistedPosition.WidgetTop == widget.Top, "Drag completion must save the final position.");
            runtime.State.Tasks.Clear();
            runtime.SaveAndRefresh();
            Named<Button>(main, "TodayViewButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(grid.Items.Count == 0 && Named<ProgressBar>(main, "TodayProgressBar").Value == 0
                && Named<TextBlock>(main, "TodayProgressText").Text == "0%", "An empty Today view must report zero progress.");
            Check(DateTime.Today == today, "The calendar day changed during Today checks; rerun away from midnight.");
            var note = new StickyNote { Title = "pending note", DesktopVisible = true, PinOnTop = false };
            runtime.State.Notes.Add(note);
            runtime.RefreshDesktopNotes();
            DrainDispatcher();
            var noteWindow = application.Windows.OfType<StickyNoteWindow>().Single();
            Named<TextBox>(noteWindow, "ContentBox").Text = "content before debounce";
            noteWindow.FlushPendingChanges();
            var savedNote = new AppDataStore(runtime.DataFilePath).Load().Notes.Single();
            Check(savedNote.Content == "content before debounce" && savedNote.HasSavedPosition
                && !Field<DispatcherTimer>(noteWindow, "_positionSaveTimer").IsEnabled,
                "Flushing a note must save pending content and layout together without waiting for debounce.");
            runtime.State.Notes.Add(new StickyNote { Title = "second note", DesktopVisible = true, PinOnTop = false });
            runtime.RefreshDesktopNotes();
            DrainDispatcher();
            var secondWindow = application.Windows.OfType<StickyNoteWindow>().Single(w => w != noteWindow);
            runtime.PersistState();
            var oldBytes = File.ReadAllBytes(runtime.DataFilePath);
            Named<TextBox>(noteWindow, "ContentBox").Text = "first unsaved edit";
            Named<TextBox>(secondWindow, "ContentBox").Text = "second unsaved edit";
            var noteSurface = Named<Border>(noteWindow, "Surface").Background;
            runtime.RefreshDesktopNotes();
            Check(Named<TextBox>(noteWindow, "ContentBox").Text == "first unsaved edit"
                && Named<TextBox>(secondWindow, "ContentBox").Text == "second unsaved edit",
                "A refresh before the debounce fires must not discard local note edits.");
            Check(ReferenceEquals(noteSurface, Named<Border>(noteWindow, "Surface").Background),
                "An unchanged note should not rebuild its background on refresh.");
            Check(runtime.TrySavePendingChanges() && File.ReadAllBytes(runtime.DataFilePath + ".previous.json").SequenceEqual(oldBytes)
                && new AppDataStore(runtime.DataFilePath).Load().Notes.Select(n => n.Content).SequenceEqual(["first unsaved edit", "second unsaved edit"]),
                "Saving pending changes must capture both notes in one write without rotating away the last good file.");
            widget.Left += 1;
            Check(runtime.TrySavePendingChanges() && new AppDataStore(runtime.DataFilePath).Load().Settings.WidgetLeft == widget.Left
                && !Field<DispatcherTimer>(widget, "_positionSaveTimer").IsEnabled,
                "Saving just after a move must capture the final position and stop the pending write.");
        }
        finally
        {
            var windows = application.Windows.Cast<Window>().ToArray();
            try
            {
                foreach (var window in windows.OfType<FloatingWidgetWindow>())
                    Field<DispatcherTimer?>(window, "_positionSaveTimer")?.Stop();
            }
            finally
            {
                try { runtime.Dispose(); } // IsExiting must be set before Close, otherwise both windows only hide.
                finally
                {
                    try
                    {
                        foreach (var window in windows) window.Close();
                        DrainDispatcher();
                        Check(application.Windows.Count == 0 && !Field<DispatcherTimer>(runtime, "_reminderTimer").IsEnabled
                            && windows.OfType<FloatingWidgetWindow>().All(window => Field<DispatcherTimer?>(window, "_positionSaveTimer")?.IsEnabled != true),
                            "Regression cleanup left a window or application timer alive.");
                    }
                    finally
                    {
                        application.MainWindow = originalMainWindow;
                        application.ShutdownMode = shutdownMode;
                    }
                }
            }
        }
    }

    private static T Named<T>(FrameworkElement owner, string name) where T : FrameworkElement
        => owner.FindName(name) as T ?? throw new InvalidOperationException($"Regression control missing: {name}.");

    private static T Field<T>(object owner, string name)
        => (T)(owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(owner.GetType().FullName, name)).GetValue(owner)!;

    private static object? Call(object owner, string name, params object?[] arguments)
        => (owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(owner.GetType().FullName, name)).Invoke(owner, arguments);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void DrainDispatcher()
        => Application.Current.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"Regression validation: {message}");
    }
}
