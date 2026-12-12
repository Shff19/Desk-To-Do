using System.Windows;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;
using DeskTodoWidget.Views;

namespace DeskTodoWidget;

public partial class App : System.Windows.Application
{
    private AppRuntime? _runtime;
    private Mutex? _singleInstance;
    private bool _ownsSingleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        InstallCrashGuards();

        if (e.Args.Any(value => string.Equals(value, "--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            RunRegressionChecks(ReadArgument(e.Args, "--test-report"));
            return;
        }

        var dataPath = ReadArgument(e.Args, "--data-path");
        if (e.Args.Any(value => string.Equals(value, "--validate-data", StringComparison.OrdinalIgnoreCase)))
        {
            var store = new AppDataStore(dataPath);
            var state = store.Load();
            store.Save(state);
            if (e.Args.Any(value => string.Equals(value, "--validate-mutations", StringComparison.OrdinalIgnoreCase)))
            {
                ValidateAutomaticPersistence(store, state);
                ValidateTaskStateConsistency();
            }
            Shutdown();
            return;
        }

        var allowMultiple = e.Args.Any(value => string.Equals(value, "--allow-multiple", StringComparison.OrdinalIgnoreCase));
        var visualTest = e.Args.Any(value => string.Equals(value, "--visual-test", StringComparison.OrdinalIgnoreCase));
        if (!allowMultiple)
        {
            _singleInstance = new Mutex(initiallyOwned: true, AppRuntime.InstanceMutexName, out var isFirstInstance);
            _ownsSingleInstance = isFirstInstance;
            if (!isFirstInstance)
            {
                AppRuntime.TrySignalRunningInstance();
                Shutdown();
                return;
            }
        }

        _runtime = new AppRuntime(new AppDataStore(dataPath), listenForActivation: !allowMultiple);
        try
        {
            _runtime.Initialize();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ThemedMessageBox.Show($"无法安全读取或保存本地数据，程序已停止启动，未使用空白数据覆盖原文件。\n请检查文件占用、目录权限和磁盘空间。\n{_runtime.DataFilePath}\n{exception.Message}",
                "Desk Todo", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        _runtime.ApplyResourcesIfChanged();

        var managementWindow = new MainWindow(_runtime);
        var widgetWindow = new FloatingWidgetWindow(_runtime);
        if (visualTest)
        {
            widgetWindow.EnableVisualTestMode();
        }
        _runtime.AttachWindows(managementWindow, widgetWindow);

        // Hiding the widget applies to this session; every launch shows it again.
        _runtime.SetWidgetVisibility(true);

        _runtime.RefreshDesktopNotes();
        if (e.Args.Contains("--show-management", StringComparer.OrdinalIgnoreCase)) _runtime.ShowManagementWindow();

        if (!string.IsNullOrWhiteSpace(_runtime.LoadWarning))
        {
            ThemedMessageBox.Show(_runtime.LoadWarning, "Desk Todo", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void InstallCrashGuards()
    {
        // An unhandled exception on the UI thread used to terminate the process before pending
        // changes were saved. Log it, try to flush data, and keep the app alive so the user
        // can save their work and restart cleanly.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnBackgroundUnhandledException;
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        var logPath = CrashLog.Write("UI 线程", e.Exception);
        try { _runtime?.TrySavePendingChanges(); }
        catch (Exception saveException) when (saveException is IOException or UnauthorizedAccessException) { }

        var message = "Desk Todo遇到意外错误，已尽力保存当前数据。\n"
            + (logPath is null ? "（错误日志写入失败）" : $"错误日志：{logPath}")
            + $"\n\n错误信息：{e.Exception.Message}\n\n建议保存工作后重启程序。";
        try
        {
            ThemedMessageBox.Show(message, "Desk Todo", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception)
        {
            MessageBox.Show(message, "Desk Todo", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        e.Handled = true;
    }

    private static void OnBackgroundUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception) CrashLog.Write("后台线程", exception);
    }

    private static void OnUnobservedTaskException(object? sender, System.Threading.Tasks.UnobservedTaskExceptionEventArgs e)
    {
        CrashLog.Write("未观察的任务", e.Exception);
        e.SetObserved();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (_runtime is not null && !_runtime.TrySavePendingChanges())
        {
            e.Cancel = true;
            ThemedMessageBox.Show("本地数据尚未保存，已请求取消注销或关机。请检查磁盘空间和文件权限后重试保存。",
                "Desk Todo", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _runtime?.Dispose();
        if (_ownsSingleInstance)
        {
            _singleInstance?.ReleaseMutex();
        }
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private static string? ReadArgument(string[] arguments, string name)
    {
        var index = Array.FindIndex(arguments, value => string.Equals(value, name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }

    private void RunRegressionChecks(string? reportPath)
    {
        if (string.IsNullOrWhiteSpace(reportPath))
        {
            Shutdown(1);
            return;
        }

        reportPath = Path.GetFullPath(reportPath);
        var directory = Path.Combine(Path.GetDirectoryName(reportPath)!, $"regression-{Guid.NewGuid():N}");
        string? error = null;
        try
        {
            Directory.CreateDirectory(directory);
            RegressionValidation.Run(directory);
        }
        catch (Exception exception)
        {
            error = exception.ToString();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                try { Directory.Delete(directory, recursive: true); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    error ??= exception.ToString();
                }
            }
        }

        try
        {
            File.WriteAllText(reportPath, JsonSerializer.Serialize(new
            {
                status = error is null ? "passed" : "failed",
                checkedAt = DateTime.Now,
                suites = new[] { "task-editing", "persistence-safety", "dashboard-navigation", "inline-drafts", "quick-capture", "live-opacity", "completion-undo", "persistent-drafts", "theme-icons", "due-reminder-scheduling", "trash-restore", "checklist-progress", "repeat-idempotency", "activity-history", "backup-import", "reminder-snooze", "shared-date-ranges", "shortcut-validation", "shortcut-overflow", "border-resize", "light-note-themes", "themed-confirmation", "calendar-window", "csv-ics-export", "extreme-dates", "appearance-cache", "legacy-checklist-reopen", "optional-draft-fields", "partial-repair-preservation", "readonly-calendar-navigation", "shortcut-control-reuse", "pending-reminder-import", "v3-job-lifecycle",
                    "capture-inbox-preview", "personal-day-planning", "work-time-blocks", "workspace-quick-find", "job-intake-correction", "focus-session", "command-palette",
                    "background-save-ordering", "delayed-focus-actions", "deferred-workbench-refresh",
                    "coalesced-note-save", "early-reminder-snooze", "task-row-reconciliation", "live-reminder-inbox", "dark-reminder-contrast",
                    "exit-retry", "job-card-reuse" },
                error
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error = exception.ToString();
        }
        Shutdown(error is null ? 0 : 1);
    }

    private static void ValidateAutomaticPersistence(AppDataStore store, AppState state)
    {
        var taskId = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        state.Tasks.Add(new TodoTask { Id = taskId, Title = "__persistence_task__" });
        state.Notes.Add(new StickyNote { Id = noteId, Title = "__persistence_note__", Content = "saved" });
        store.Save(state);

        var withAdditions = store.Load();
        if (!withAdditions.Tasks.Any(task => task.Id == taskId)
            || !withAdditions.Notes.Any(note => note.Id == noteId))
        {
            throw new InvalidDataException("Task or note creation was not persisted.");
        }

        withAdditions.Tasks.Remove(withAdditions.Tasks.First(task => task.Id == taskId));
        withAdditions.Notes.Remove(withAdditions.Notes.First(note => note.Id == noteId));
        store.Save(withAdditions);

        var afterDeletions = store.Load();
        if (afterDeletions.Tasks.Any(task => task.Id == taskId)
            || afterDeletions.Notes.Any(note => note.Id == noteId))
        {
            throw new InvalidDataException("Task or note deletion was not persisted.");
        }
    }

    private static void ValidateTaskStateConsistency()
    {
        var completed = new TodoTask
        {
            StepTotal = 4,
            StepCurrent = 2,
            Progress = 50,
            Status = TodoStatus.InProgress
        };
        completed.Status = TodoStatus.Completed;
        if (completed.StepCurrent != completed.StepTotal || completed.Progress != 100)
        {
            throw new InvalidDataException("Completing a stepped task did not finish its steps.");
        }

        var repaired = new TodoTask
        {
            StepTotal = 4,
            StepCurrent = 4,
            Progress = 100,
            Status = TodoStatus.InProgress
        };
        repaired.Normalize();
        if (repaired.Status != TodoStatus.Completed || repaired.Progress != 100)
        {
            throw new InvalidDataException("Completed step state was not normalized.");
        }

        var edited = new TodoTask
        {
            StepTotal = 10,
            StepCurrent = 8,
            Progress = 80,
            Status = TodoStatus.InProgress
        };
        var existing = new TodoTask
        {
            StepTotal = 5,
            StepCurrent = 3,
            Progress = 60,
            Status = TodoStatus.InProgress
        };
        existing.CopyFrom(edited);
        if (existing.StepTotal != 10 || existing.StepCurrent != 8 || existing.Progress != 80)
        {
            throw new InvalidDataException("Editing a stepped task truncated its current step.");
        }

        var displaySettings = new WidgetSettings
        {
            BackgroundOpacityPercent = -1,
            ContentOpacityPercent = -1,
            TextOpacityPercent = 0,
            WidgetSummaryVisible = false
        };
        if (displaySettings.BackgroundOpacityPercent != 0
            || displaySettings.ContentOpacityPercent != 0
            || displaySettings.TextOpacityPercent != 20
            || displaySettings.WidgetSummaryVisible)
        {
            throw new InvalidDataException("Layered display settings were not normalized.");
        }

        if (!WidgetThemeCatalog.TryNormalizeTextColor("12abef", out var normalizedColor, out var customColor)
            || normalizedColor != "#12ABEF"
            || customColor != System.Windows.Media.Color.FromRgb(0x12, 0xAB, 0xEF)
            || WidgetThemeCatalog.TryNormalizeTextColor("not-a-color", out _, out _))
        {
            throw new InvalidDataException("Custom text color validation failed.");
        }

        if (WidgetThemeCatalog.ThemeChoices.Count < 14
            || WidgetThemeCatalog.ThemeChoices.Select(choice => choice.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != WidgetThemeCatalog.ThemeChoices.Count
            || WidgetThemeCatalog.TextChoices.Count < 8)
        {
            throw new InvalidDataException("Theme catalog is incomplete or contains duplicate keys.");
        }

        var iconTheme = WidgetThemeCatalog.GetTheme("forest");
        var iconText = WidgetThemeCatalog.GetText("neutral").Primary;
        using var icon = AppIconFactory.CreateTrayIcon(iconTheme, iconText);
        if (icon.Handle == nint.Zero)
        {
            throw new InvalidDataException("Adaptive tray icon generation failed.");
        }
    }
}
