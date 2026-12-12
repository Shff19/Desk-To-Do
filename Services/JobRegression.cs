using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskTodoWidget.JobKernel;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal static class JobRegression
{
    public static void Run(string directory)
    {
        JobKernelChecks.Run(Path.Combine(directory, "job-kernel"));
        CheckStoreMigration(directory);
        CheckPureV3BackupAndThemeIsolation(directory);
        CheckDemoLoads();
        CheckWidget(directory);
    }

    static void CheckStoreMigration(string directory)
    {
        var path = Path.Combine(directory, "schema4.json");
        File.WriteAllText(path, """
        {
          "schemaVersion": 4,
          "tasks": [{
            "id": "77777777-7777-4777-8777-777777777777",
            "title": "个人待办",
            "notes": "不要升成作业单",
            "repeat": "Weekly",
            "repeatAnchorDay": 31,
            "reminderAt": "2026-11-20T09:00:00"
          }],
          "notes": [{ "id": "88888888-8888-4888-8888-888888888888", "title": "侧槽便签", "content": "还在" }],
          "shortcuts": [{ "id": "99999999-9999-4999-8999-999999999999", "name": "本地文件夹", "target": "https://example.com" }],
          "quickDraft": { "title": "未保存的快记", "project": "手册" },
          "inlineDrafts": { "77777777-7777-4777-8777-777777777777": { "text": ["草稿"] } },
          "reminderInbox": ["77777777-7777-4777-8777-777777777777"],
          "dueReminderDeliveries": { "77777777-7777-4777-8777-777777777777": "2026-11-12T09:00:00" },
          "taskActivities": [{ "taskId": "77777777-7777-4777-8777-777777777777", "action": "创建", "details": "历史也保留" }],
          "settings": { "widgetTheme": "ocean" }
        }
        """);
        var store = new AppDataStore(path);
        var loaded = store.Load();
        Check(loaded.SchemaVersion == 5, "Schema 4 must migrate to 5.");
        Check(loaded.Jobs.Count == 0 && loaded.Events.Count == 0 && loaded.Intake.Count == 0, "Old todos must not become jobs.");
        var task = loaded.Tasks.Single();
        Check(task.Title == "个人待办" && task.Notes == "不要升成作业单" && task.Repeat == RepeatRule.Weekly && task.RepeatAnchorDay == 31,
            "Repeat anchor and todo text must survive migration.");
        Check(task.ReminderAt == new DateTime(2026, 11, 20, 9, 0, 0), "Reminder must survive migration.");
        Check(loaded.Notes.Single().Title == "侧槽便签" && loaded.Shortcuts.Single().Name == "本地文件夹", "Notes and shortcuts must survive.");
        Check(loaded.QuickDraft.Title == "未保存的快记" && loaded.InlineDrafts[task.Id].Text.Single() == "草稿", "Drafts must survive.");
        Check(loaded.ReminderInbox.Single() == task.Id && loaded.DueReminderDeliveries.ContainsKey(task.Id), "Reminder inbox must survive.");
        Check(loaded.TaskActivities.Single().Details == "历史也保留" && loaded.Settings.WidgetTheme == "ocean", "History and settings must survive.");
        store.Save(loaded);
        using var saved = JsonDocument.Parse(File.ReadAllText(path));
        Check(!saved.RootElement.TryGetProperty("tasks", out _), "Saved schema 5 must not put todos back at the root.");
        Check(saved.RootElement.GetProperty("personal").GetProperty("tasks")[0].GetProperty("repeatAnchorDay").GetInt32() == 31,
            "Saved personal slot must keep the repeat anchor.");
        Check(saved.RootElement.GetProperty("jobs").GetArrayLength() == 0, "Saving a migrated workspace must keep jobs empty.");
    }

    static void CheckPureV3BackupAndThemeIsolation(string directory)
    {
        var pureV3 = Path.Combine(directory, "pure-v3-backup.json");
        File.WriteAllText(pureV3, """
        {
          "schemaVersion": 5,
          "jobs": [{
            "id": "12121212-1212-4212-8212-121212121212",
            "client": "纯V3备份客户",
            "languagePair": "en-US > zh-CN"
          }],
          "events": []
        }
        """);
        var restored = AppDataStore.ReadBackup(pureV3);
        Check(restored.Jobs.Single().Client == "纯V3备份客户" && restored.Tasks.Count == 0,
            "ReadBackup must accept valid Schema 5 files with jobs even when personal.tasks was omitted.");

        var primaryStore = new AppDataStore(Path.Combine(directory, "inst-a.json"));
        var secondaryStore = new AppDataStore(Path.Combine(directory, "inst-b.json"));
        using var first = new AppRuntime(primaryStore, listenForActivation: false);
        first.State.Settings.WidgetTheme = "ocean";
        using (var second = new AppRuntime(secondaryStore, listenForActivation: false))
        {
            second.State.Settings.WidgetTheme = "night";
            Check(ThemedWindows.Settings().WidgetTheme == "night", "Second runtime owns settings while active.");
        }
        Check(ThemedWindows.Settings().WidgetTheme == "ocean", "Disposing secondary runtime must restore primary runtime theme provider.");
    }

    static void CheckDemoLoads()
    {
        var demo = FindUp("TestData", "v3-demo", "desk-todo-native.json");
        var store = new AppDataStore(Path.Combine(Path.GetTempPath(), "desk-todo-demo-load-" + Guid.NewGuid().ToString("N") + ".json"));
        File.Copy(demo, store.DataFilePath);
        var state = store.Load();
        Check(state.SchemaVersion == 5 && state.Tasks.Single().Title == "个人备忘：不要升成作业单" && state.Tasks.Single().Repeat == RepeatRule.Weekly,
            "Demo data must load the personal repeating todo.");
        Check(state.Notes.Single().Content.Contains("便签", StringComparison.Ordinal), "Demo note must load.");
        Check(state.Jobs.Count == 4 && state.Jobs.All(job => job.Client != state.Tasks.Single().Title), "Demo jobs must not absorb the personal todo.");
        var strip = ExceptionStripCalculator.Build(state.Jobs, state.Events, state.Intake, DateTime.Today);
        Check(strip.Summary.StartsWith("今日 2 单在窗，无冲突。", StringComparison.Ordinal), "Demo load must produce the calm morning line.");
        try { File.Delete(store.DataFilePath); } catch (IOException) { }
    }

    static void CheckWidget(string directory)
    {
        var root = Path.Combine(directory, "job-ui");
        Directory.CreateDirectory(root);
        var good = Path.Combine(root, "clean.txt");
        var late = Path.Combine(root, "late.txt");
        var bad = Path.Combine(root, "titles.csv");
        File.WriteAllText(good, "客户: 北辰出版\n语对: en-US > zh-CN\n窗口: 2020-01-01 ~ 2099-12-31\n项目: 秋季手册\n");
        File.WriteAllText(late, "客户: 西岭\n语对: en-US > zh-CN\n窗口: 2019-01-01 ~ 2020-01-01\n项目: 手册修订\n缺文件: ch03.docx\n");
        File.WriteAllText(bad, "标题,日期,备注\n买牛奶,2026-11-12,不要写成作业\n");
        using var runtime = new AppRuntime(new AppDataStore(Path.Combine(root, "ui.json")), listenForActivation: false);
        runtime.State.Settings.WidgetAlwaysOnTop = false;
        runtime.State.Settings.StartWithWindows = false;
        runtime.State.Settings.Reminders.Enabled = false;
        runtime.State.Tasks.Add(new TodoTask
        {
            Title = "个人备忘：不要升成作业单",
            Notes = "侧槽",
            Repeat = RepeatRule.Weekly,
            ReminderAt = new DateTime(2027, 6, 4, 9, 0, 0),
            DueDate = DateTime.Today
        });
        var before = runtime.State.Tasks.Count;
        runtime.IngestJobPaths([good, late, bad]);
        Check(runtime.State.Tasks.Count == before, "Intake must not add personal todos.");
        Check(runtime.State.Intake.Count(item => item.Disposition == IntakeDisposition.Unrecognized) == 1, "The title CSV must be unrecognized.");
        foreach (var item in runtime.State.Intake.Where(item => item.Disposition == IntakeDisposition.PendingConfirmation).ToArray())
        {
            runtime.ConfirmIntake(item.Id);
        }
        Check(runtime.State.Jobs.Count == 2 && runtime.State.Tasks.Count == before, "Confirmation creates jobs only.");
        var widget = new FloatingWidgetWindow(runtime) { Topmost = false };
        var main = new MainWindow(runtime) { Topmost = false };
        try
        {
            widget.Show();
            main.Show();
            WaitUntil(() => widget.IsLoaded && main.IsLoaded);
            Drain();
            var summary = (TextBlock)widget.FindName("ExceptionSummary")!;
            Check(summary.Text.Contains("无冲突", StringComparison.Ordinal) && summary.Text.Contains("需要处理", StringComparison.Ordinal),
                "The exception strip must be the morning line.");
            Check(((StackPanel)widget.FindName("TaskPanel")!).Visibility == Visibility.Collapsed, "Personal todos must start collapsed when jobs exist.");
            Check(((StackPanel)widget.FindName("InWindowJobList")!).Visibility == Visibility.Collapsed, "Clean in-window jobs must start collapsed in morning view.");
            Check(Walk(widget).OfType<TextBlock>().Any(block => block.Text.StartsWith("待识别", StringComparison.Ordinal)), "Unrecognized intake must be visible.");
            Check(!Walk(widget).OfType<TextBlock>().Any(block => block.Text.StartsWith("待确认", StringComparison.Ordinal)),
                "Confirmed intake must leave the pending slot.");
            var reject = Walk(widget).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "驳回待识别");
            var existingException = ((StackPanel)widget.FindName("ExceptionList")!).Children[0];
            reject.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
            Check(runtime.State.Tasks.Count == before && runtime.State.Intake.Single(item => item.Origin == bad).Disposition == IntakeDisposition.Rejected,
                "Rejecting an unrecognized file must not create a todo.");
            Check(((StackPanel)widget.FindName("ExceptionList")!).Children[0] == existingException,
                "Updating intake should not recreate unchanged exception cards.");

            // Expand clean in-window jobs on widget and verify visibility & action buttons.
            var inWindowBtn = (Button)widget.FindName("InWindowJobsButton")!;
            Check(inWindowBtn.Visibility == Visibility.Visible, "In-window clean jobs toggle must be visible when clean jobs exist.");
            inWindowBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
            Check(((StackPanel)widget.FindName("InWindowJobList")!).Visibility == Visibility.Visible
                && Walk((StackPanel)widget.FindName("InWindowJobList")!).OfType<TextBlock>().Any(b => b.Text.Contains("北辰出版", StringComparison.Ordinal)),
                "Expanding in-window jobs must render clean active jobs.");

            ((Button)widget.FindName("PersonalSlotButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
            Check(((StackPanel)widget.FindName("TaskPanel")!).Visibility == Visibility.Visible, "The personal slot must open.");
            Check(Walk((StackPanel)widget.FindName("TaskPanel")!).OfType<TextBlock>().Any(block => block.Text == "个人备忘：不要升成作业单"),
                "The repeating personal todo must still render.");
            var chase = Walk(widget).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "复制催稿草稿");
            chase.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
            Check(runtime.State.Events.Any(item => item.Kind == JobEventKind.ChaseCopied && item.Detail.Contains("ch03.docx", StringComparison.Ordinal)),
                "The chase button must append an event with the missing file.");
            Check(runtime.State.Tasks.Count == before && !runtime.State.Jobs.Any(job => JobPhase.IsLanded(runtime.State.Events, job.Id)),
                "Chase must not land a job or add a todo.");

            // Verify clipboard/text intake and MainWindow JobWorkbenchTab.
            runtime.IngestJobText("客户\t语对\t交付日\n星海互娱\ten-US > zh-CN\t2026年12月10日\n", "剪贴板");
            Drain();
            Check(runtime.State.Tasks.Count == before && runtime.State.Intake.Any(i => i.Disposition == IntakeDisposition.PendingConfirmation && i.Draft?.Client == "星海互娱"),
                "Pasted TSV text must create a pending confirmation draft without touching personal tasks.");
            var tabs = (TabControl)main.FindName("WorkspaceTabs")!;
            Check(tabs.Items.Count == 4, "MainWindow must expose the fourth V3 Job Workbench tab while keeping personal tabs 0..2.");
            tabs.SelectedIndex = 3;
            Drain();
            Check(Walk(main).OfType<TextBlock>().Any(b => b.Text.Contains("西岭", StringComparison.Ordinal)),
                "MainWindow Job Workbench must display exception jobs by default.");
            var search = Walk(main).OfType<TextBox>().Single(b => AutomationProperties.GetName(b) == "搜索作业单");
            var originalCard = Walk(main).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "打开工作台作业详情");
            search.Text = "CH03";
            Check(Walk(main).Contains(originalCard), "Filtering by a matching file should retain the existing job card.");
            search.Text = "no-such-job";
            Check(!Walk(main).Contains(originalCard), "Filtering must exclude jobs with no matches.");
            search.Clear();
            Check(Walk(main).Contains(originalCard), "Clearing the query must restore the same job card.");

            // Open and close JobDetailsWindow to verify reschedule probe & event trail rendering.
            var targetJob = runtime.State.Jobs.First(j => j.Client == "北辰出版");
            runtime.ShowJobDetails(targetJob.Id);
            Drain();
            var detailsWin = Application.Current.Windows.OfType<JobDetailsWindow>().Single();
            var probeReport = runtime.ProbeJobReschedule(targetJob.Id, new DateTime(2026, 11, 20), new DateTime(2026, 11, 25));
            Drain();
            Check(probeReport.Contains("改期窗口试算", StringComparison.Ordinal)
                && runtime.State.Events.Any(e => e.JobId == targetJob.Id && e.Kind == JobEventKind.ProbeRecorded),
                "JobDetails reschedule probe must append a ProbeRecorded event.");
            detailsWin.Close();
        }
        finally
        {
            main.Close();
            widget.Close();
        }
    }

    static string FindUp(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var hop = 0; hop < 8 && dir is not null; hop++, dir = dir.Parent)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return candidate;
        }
        throw new InvalidOperationException("Missing fixture " + Path.Combine(parts));
    }

    static void WaitUntil(Func<bool> ready)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        var deadline = DateTime.UtcNow.AddSeconds(5);
        timer.Tick += (_, _) =>
        {
            if (ready() || DateTime.UtcNow >= deadline) frame.Continue = false;
        };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
    }

    static void Drain()
        => Application.Current.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var next in Walk(child)) yield return next;
        }
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Job regression: " + message);
    }
}
