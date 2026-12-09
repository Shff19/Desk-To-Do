using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace DeskTodoWidget.Services;

/// <summary>
/// Coordinates persistence, tray behavior, reminders, floating windows, and UI refreshes.
/// The application is deliberately local-first: no task data leaves this machine.
/// </summary>
public sealed partial class AppRuntime : IDisposable
{
#if PORTABLE
    private static string InstanceSuffix => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(AppContext.BaseDirectory).ToUpperInvariant())))[..20];
    public static string InstanceMutexName => "Local\\DeskTodoWidget.Portable." + InstanceSuffix;
    private static string ActivateEventName => InstanceMutexName + ".Activate";
#else
    public static string InstanceMutexName => "Local\\DeskTodoWidget.Native.V1";
    private const string ActivateEventName = "Local\\DeskTodoWidget.Native.Activate";
#endif
    private const string AutoStartValueName = "DeskTodoWidget";
    private readonly AppDataStore _store;
    private readonly bool _enableSystemIntegration;
    private readonly Dictionary<Guid, StickyNoteWindow> _noteWindows = [];
    private readonly DispatcherTimer _reminderTimer;
    private readonly DispatcherTimer _saveRetryTimer;
    private readonly EventWaitHandle _activateEvent;
    private readonly Thread _activateThread;
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ContextMenuStrip? _trayMenu;
    private Drawing.Icon? _trayAppIcon;
    private string _trayAppearanceKey = string.Empty;
    private string _appliedResourceKey = string.Empty;
    private System.Windows.Media.Color? _cachedReminderHighlightColor;
    private readonly object _backgroundSaveGate = new();
    private Task _backgroundSaveTask = Task.CompletedTask;
    private bool _isExiting;
    private bool _stateLoaded;
    private readonly ReminderPlayback _reminderPlayback = new();
    private readonly Func<WidgetSettings> _previousThemeSettings;
    private readonly Func<WidgetSettings> _themeSettings;
    private DateTime _lastReminderDay = DateTime.Today;

    public AppRuntime(AppDataStore? store = null, bool listenForActivation = true)
    {
        _previousThemeSettings = ThemedWindows.Settings;
        _themeSettings = () => State.Settings;
        ThemedWindows.Settings = _themeSettings;
        StateChanged += (_, _) => ThemedWindows.Refresh();
        _store = store ?? new AppDataStore();
        _enableSystemIntegration = listenForActivation;
        _reminderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        _reminderTimer.Tick += (_, _) => CheckReminders();
        _reminderPlayback.Failed += message => Announce(message);
        _saveRetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _saveRetryTimer.Tick += (_, _) => PersistState();
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, listenForActivation ? ActivateEventName : null);
        _activateThread = new Thread(WatchActivationRequests)
        {
            IsBackground = true,
            Name = "DeskTodoWidget.Activate"
        };
        _activateThread.Start();
        SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
    }

    public AppState State { get; private set; } = new();
    public MainWindow? ManagementWindow { get; private set; }
    public FloatingWidgetWindow? WidgetWindow { get; private set; }
    public string DataFilePath => _store.DataFilePath;
    public string? LoadWarning => _store.LastLoadWarning;
    public bool IsExiting => _isExiting;
    public string? LastSaveError { get; private set; }
    public bool HasUnsavedChanges => LastSaveError is not null;

    public event EventHandler? StateChanged;
    public event EventHandler? SaveStatusChanged;

    public void Initialize()
    {
        State = _store.Load();
        _stateLoaded = true;
        if (State.Settings.StartWithWindows)
        {
            try
            {
                ApplyStartWithWindows(true);
            }
            catch
            {
                State.Settings.StartWithWindows = false;
            }
        }

        CreateTrayIcon();
        _reminderTimer.Start();
        if (_enableSystemIntegration)
        {
            DesktopNotifications.Listen(argument => RunOnUi(() => HandleReminderCommand(argument)));
        }
    }

    public void AttachWindows(MainWindow managementWindow, FloatingWidgetWindow widgetWindow)
    {
        ManagementWindow = managementWindow;
        WidgetWindow = widgetWindow;
        managementWindow.IsVisibleChanged += (_, _) => RefreshWindowLayers();
        managementWindow.StateChanged += (_, _) => RefreshWindowLayers();
        widgetWindow.SourceInitialized += (_, _) => RegisterQuickCaptureHotkey();
        widgetWindow.Loaded += (_, _) => { if (_stateLoaded) { CheckReminders(); if (State.ReminderInbox.Count > 0) PresentReminders(); } };
        RefreshTrayAppearance(force: true);
    }

    public IReadOnlyList<string> GetProjects()
        => State.Tasks
            .Where(task => !task.IsDeleted)
            .Select(task => task.Project)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public IReadOnlyList<string> GetCategories()
        => State.Tasks
            .Where(task => !task.IsDeleted)
            .Select(task => task.Category)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public void CreateTask()
    {
        var editor = new TaskEditorWindow(this, null);
        SetDialogOwner(editor);
        if (editor.ShowDialog() != true || editor.Result is null)
        {
            return;
        }

        State.Tasks.Add(editor.Result);
        RecordActivity(editor.Result, "创建");
        SaveAndRefresh();
        Announce("已添加：" + editor.Result.Title, editor.Result.Id);
        if (ManagementWindow?.IsVisible == true) ManagementWindow.SelectTask(editor.Result.Id);
    }

    public void EditTask(TodoTask? task)
    {
        if (task is null)
        {
            return;
        }

        var editor = new TaskEditorWindow(this, task);
        SetDialogOwner(editor);
        if (editor.ShowDialog() != true || editor.Result is null)
        {
            return;
        }

        var wasCompleted=task.IsCompleted;
        task.CopyFrom(editor.Result);
        CommitTaskChange(task, wasCompleted, "编辑");
        SaveAndRefresh();
    }

    public void DeleteTask(TodoTask? task)
    {
        if (task is null)
        {
            return;
        }

        if (task.IsDeleted) { PermanentlyDeleteTask(task); return; }
        task.DeletedAt = DateTime.Now;
        task.UpdatedAt = DateTime.Now;
        CloseTaskReminder(task.Id);
        RecordActivity(task, "移入回收站");
        SetUndo(() => RestoreTask(task), "恢复删除的待办");
        SaveAndRefresh();
    }

    public void ToggleTaskCompleted(TodoTask? task, bool completed)
    {
        if (task is null || task.IsDeleted || task.IsCompleted == completed)
        {
            return;
        }

        if (completed)
        {
            task.RememberCompletionState();
            foreach (var item in task.Checklist) item.Done = true;
            task.Status = TodoStatus.Completed;
            task.StepCurrent = task.StepTotal;
            task.Progress = 100;
        }
        else if (task.BeforeCompletion is { } previous)
        {
            task.StepTotal = previous.StepTotal; task.StepCurrent = previous.StepCurrent;
            task.Progress = previous.Progress; task.Status = previous.Status; task.BeforeCompletion = null;
            foreach (var item in task.Checklist) item.Done = previous.CompletedChecklistIds.Contains(item.Id);
        }
        else
        {
            // Backups from older versions may not have BeforeCompletion. Reopen
            // the last checklist item as well as its numeric progress; otherwise
            // Normalize immediately marks the task completed again on save.
            if (task.Checklist.LastOrDefault(item => item.Done) is { } lastDone) lastDone.Done = false;
            if (task.StepTotal > 0 && task.StepCurrent >= task.StepTotal)
            {
                task.StepCurrent = Math.Max(0, task.StepTotal - 1);
            }

            task.Progress = task.StepTotal > 0
                ? (int)Math.Round(task.StepCurrent * 100.0 / task.StepTotal)
                : 0;
            task.Status = task.Progress > 0 ? TodoStatus.InProgress : TodoStatus.NotStarted;
        }

        task.UpdatedAt = DateTime.Now;
        CommitTaskChange(task, !completed, completed ? "完成" : "重新打开");
        if (completed) TrackCompletion(task);
        else { Notice = "已重新打开：" + task.Title; NoticeTaskId = task.Id; }
        SaveAndRefresh();
    }

    public void AddQuickTask(string title, DateTime? dueDate, string project)
    {
        if (!string.IsNullOrWhiteSpace(title)) AddQuickTask(QuickCaptureParser.Analyze(title, dueDate, project, DateTime.Today), null);
    }

    internal TodoTask AddQuickTask(QuickCaptureResult parsed, string? sourceTarget)
    {
        var task = new TodoTask
        {
            Title = parsed.Title,
            Project = parsed.Project,
            DueDate = parsed.DueDate,
            ReminderAt = parsed.ReminderAt,
            Priority = parsed.Priority,
            NeedsTriage = parsed.Fields == QuickField.None,
            SourceTarget = sourceTarget,
            Status = TodoStatus.NotStarted,
            ShowOnWidget = true
        };
        State.Tasks.Add(task);
        RecordActivity(task, "快速创建");
        SaveAndRefresh();
        return task;
    }

    public void AdjustTaskStep(TodoTask task, int offset)
    {
        if (task.IsDeleted) return;
        if (task.Checklist.Count > 0)
        {
            var item = offset > 0 ? task.Checklist.FirstOrDefault(item => !item.Done) : task.Checklist.LastOrDefault(item => item.Done);
            if (item is not null) SetChecklistDone(task, item, offset > 0);
            return;
        }
        if (task.StepTotal <= 0 || offset == 0)
        {
            return;
        }

        var wasCompleted=task.IsCompleted;
        if (!wasCompleted && task.StepCurrent + Math.Sign(offset) >= task.StepTotal) task.RememberCompletionState();
        task.StepCurrent = Math.Clamp(task.StepCurrent + Math.Sign(offset), 0, task.StepTotal);
        task.Progress = (int)Math.Round(task.StepCurrent * 100.0 / task.StepTotal);
        task.Status = task.StepCurrent == task.StepTotal
            ? TodoStatus.Completed
            : task.StepCurrent > 0 ? TodoStatus.InProgress : TodoStatus.NotStarted;
        task.UpdatedAt = DateTime.Now;
        CommitTaskChange(task, wasCompleted, "调整进度");
        SaveAndRefresh();
    }

    public void HideTaskFromWidget(TodoTask task)
    {
        task.ShowOnWidget = false;
        task.UpdatedAt = DateTime.Now;
        RecordActivity(task, "从悬浮窗隐藏");
        SaveAndRefresh();
    }

    public void PinShortcut(QuickShortcut shortcut)
    {
        EnsureFavoritesInitialized();
        var ids = State.Settings.FavoriteShortcutIds;
        ids.Remove(shortcut.Id);
        ids.Insert(0, shortcut.Id);
        State.Settings.FavoriteShortcutIds = ids.ToList();
        State.Settings.ShortcutsInitialized = true;
        SaveAndRefresh();
    }

    public void UnpinShortcut(QuickShortcut shortcut)
    {
        if (!State.Settings.ShortcutsInitialized && State.Settings.FavoriteShortcutIds.Count == 0)
        {
            State.Settings.FavoriteShortcutIds = State.Shortcuts
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(item => item.Id)
                .ToList();
        }
        State.Settings.FavoriteShortcutIds.Remove(shortcut.Id);
        State.Settings.ShortcutsInitialized = true;
        SaveAndRefresh();
    }

    public void CreateNote()
    {
        var editor = new StickyNoteEditorWindow(null);
        SetDialogOwner(editor);
        if (editor.ShowDialog() != true || editor.Result is null)
        {
            return;
        }

        State.Notes.Add(editor.Result);
        SaveAndRefresh();
        RefreshDesktopNotes();
    }

    public void EditNote(StickyNote? note)
    {
        if (note is null)
        {
            return;
        }

        var editor = new StickyNoteEditorWindow(note);
        SetDialogOwner(editor);
        if (editor.ShowDialog() != true || editor.Result is null)
        {
            return;
        }

        note.CopyFrom(editor.Result);
        SaveAndRefresh();
        RefreshDesktopNotes();
    }

    public void DeleteNote(StickyNote? note)
    {
        if (note is null)
        {
            return;
        }

        var result = ThemedMessageBox.Show(
            $"确定删除便签“{note.Title}”吗？",
            "删除便签",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        State.Notes.Remove(note);
        SetUndo(() => State.Notes.Add(note), "恢复删除的便签");
        SaveAndRefresh();
        RefreshDesktopNotes();
    }

    public void CreateShortcut()
    {
        var editor = new ShortcutEditorWindow(null);
        SetDialogOwner(editor);
        if (editor.ShowDialog() != true || editor.Result is null)
        {
            return;
        }

        State.Shortcuts.Add(editor.Result);
        PinShortcut(editor.Result);
    }

    public void EditShortcut(QuickShortcut? shortcut)
    {
        if (shortcut is null)
        {
            return;
        }

        var editor = new ShortcutEditorWindow(shortcut);
        SetDialogOwner(editor);
        if (editor.ShowDialog() != true || editor.Result is null)
        {
            return;
        }

        shortcut.CopyFrom(editor.Result);
        SaveAndRefresh();
    }

    public void DeleteShortcut(QuickShortcut? shortcut)
    {
        if (shortcut is null)
        {
            return;
        }

        var result = ThemedMessageBox.Show(
            $"确定删除快捷方式“{shortcut.Name}”吗？",
            "删除快捷方式",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        var favoriteIds = State.Settings.FavoriteShortcutIds.ToList();
        State.Shortcuts.Remove(shortcut);
        SetUndo(() => { State.Shortcuts.Add(shortcut); State.Settings.FavoriteShortcutIds = favoriteIds; }, "恢复删除的快捷入口");
        SaveAndRefresh();
    }

    public void LaunchShortcut(QuickShortcut? shortcut)
    {
        if (shortcut is null)
        {
            return;
        }

        var target = NormalizeShortcutTarget(shortcut.Target);
        if (string.IsNullOrWhiteSpace(target))
        {
            ShowError("该快捷方式尚未填写网址或文件路径。");
            return;
        }

        var allowedProtocols = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mailto", "onenote", "ms-teams", "slack", "obsidian", "vscode", "notion"
        };
        var parsed = Uri.TryCreate(target, UriKind.Absolute, out var uri);
        var isWebAddress = parsed
            && uri is not null
            && (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
        var isProtocolTarget = parsed
            && uri is not null
            && !uri.IsFile
            && allowedProtocols.Contains(uri.Scheme);
        var isLocalTarget = File.Exists(target) || Directory.Exists(target);

        if (!isWebAddress && !isProtocolTarget && !isLocalTarget)
        {
            ShowError("快捷方式目标不存在，或使用了未在安全白名单内的协议。仅支持 http/https、受信任应用链接或本机文件/目录。");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = isWebAddress || isProtocolTarget ? uri!.AbsoluteUri : target,
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            ShowError($"无法启动“{shortcut.Name}”。\n{exception.Message}");
        }
    }

    public void ToggleWidget()
    {
        if (WidgetWindow is null)
        {
            return;
        }

        var shouldShow = !WidgetWindow.IsVisible;
        State.Settings.WidgetVisible = shouldShow;

        if (shouldShow)
        {
            WidgetWindow.Show();
            WidgetWindow.Activate();
        }
        else
        {
            WidgetWindow.Hide();
        }

        SaveAndRefresh();
    }

    public void SetWidgetVisibility(bool visible)
    {
        if (WidgetWindow is null)
        {
            return;
        }

        var changed = State.Settings.WidgetVisible != visible;
        State.Settings.WidgetVisible = visible;
        if (visible)
        {
            WidgetWindow.Show();
        }
        else
        {
            WidgetWindow.Hide();
        }

        if (changed)
        {
            SaveAndRefresh();
        }
        else
        {
            RefreshTrayAppearance();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ToggleWidgetLock()
    {
        State.Settings.WidgetLocked = !State.Settings.WidgetLocked;
        SaveAndRefresh();
    }

    public void ShowManagementWindow()
    {
        if (ManagementWindow is null)
        {
            return;
        }

        ManagementWindow.Show();
        if (ManagementWindow.WindowState == WindowState.Minimized)
        {
            ManagementWindow.WindowState = WindowState.Normal;
        }

        ManagementWindow.Activate();
        ManagementWindow.Topmost = true;
        ManagementWindow.Topmost = false;
        ManagementWindow.Focus();
    }

    public void OpenTaskInManagement(TodoTask task)
    {
        ShowTaskDetails(task);
    }

    public void RefreshDesktopNotes()
    {
        var visibleNotes = State.Notes.Where(note => note.DesktopVisible).ToList();
        var visibleIds = visibleNotes.Select(note => note.Id).ToHashSet();

        foreach (var window in _noteWindows
                     .Where(pair => !visibleIds.Contains(pair.Key))
                     .Select(pair => pair.Value)
                     .ToList())
        {
            window.CloseForRuntime();
        }

        var offset = 0;
        foreach (var note in visibleNotes)
        {
            if (_noteWindows.TryGetValue(note.Id, out var existing))
            {
                existing.RefreshFromNote();
                continue;
            }

            var window = new StickyNoteWindow(this, note);
            window.Closed += (_, _) => _noteWindows.Remove(note.Id);
            _noteWindows[note.Id] = window;
            window.Left = note.HasSavedPosition
                ? note.DesktopLeft
                : Math.Max(20, State.Settings.WidgetLeft + 360 + offset * 18);
            window.Top = note.HasSavedPosition
                ? note.DesktopTop
                : Math.Max(20, State.Settings.WidgetTop + offset * 18);
            window.Show();
            offset++;
        }
    }

    public void SaveAndRefresh()
    {
        UpdateReminderHighlights();
        PersistState();
        ApplyResourcesIfChanged();
        RefreshTrayAppearance();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void ApplyResourcesIfChanged(bool force = false)
    {
        var s = State.Settings;
        var key = $"{s.WidgetTheme}|{s.WidgetTextColor}|{s.WidgetCustomTextColor}|{s.MenuTextColor}|{s.MenuFontFamily}|{s.MenuFontSize}|{s.MenuBold}|{s.MenuItalic}|{s.TaskFontFamily}|{s.TaskFontSize}|{s.TaskBold}|{s.TaskItalic}";
        if (!force && string.Equals(_appliedResourceKey, key, StringComparison.Ordinal))
        {
            return;
        }
        WidgetThemeCatalog.ApplyApplicationResources(s.WidgetTheme, s.WidgetTextColor, s.WidgetCustomTextColor);
        TypographySettings.Apply(s);
        _appliedResourceKey = key;
    }

    public void PersistWidgetPosition(double left, double top, bool background = false)
    {
        State.Settings.WidgetLeft = left;
        State.Settings.WidgetTop = top;
        if (background) PersistStateBackground();
        else PersistState();
    }

    public void PersistStateBackground()
    {
        if (_isExiting)
        {
            PersistState();
            return;
        }
        State.Normalize();
        byte[] snapshot;
        try
        {
            snapshot = _store.SerializeSnapshot(State);
        }
        catch (Exception)
        {
            PersistState();
            return;
        }
        lock (_backgroundSaveGate)
        {
            _backgroundSaveTask = _backgroundSaveTask.ContinueWith(_ =>
            {
                try
                {
                    _store.SaveSnapshot(snapshot);
                    if (LastSaveError is not null)
                    {
                        RunOnUi(() =>
                        {
                            LastSaveError = null;
                            _saveRetryTimer.Stop();
                            SaveStatusChanged?.Invoke(this, EventArgs.Empty);
                        });
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    RunOnUi(() =>
                    {
                        var previousError = LastSaveError;
                        LastSaveError = exception.Message;
                        if (!_isExiting)
                        {
                            _saveRetryTimer.Start();
                            if (previousError is null)
                            {
                                Notify("修改尚未保存", "写入本地数据失败。修改仍在内存中，程序将每 15 秒重试，请勿强制退出。");
                            }
                        }
                        if (previousError != LastSaveError) SaveStatusChanged?.Invoke(this, EventArgs.Empty);
                    });
                }
            }, TaskScheduler.Default);
        }
    }

    private void WaitForBackgroundSave()
    {
        Task pending;
        lock (_backgroundSaveGate) pending = _backgroundSaveTask;
        try { pending.GetAwaiter().GetResult(); }
        catch { }
    }

    public bool PersistState()
    {
        WaitForBackgroundSave();
        var previousError = LastSaveError;
        try
        {
            _store.Save(State);
            LastSaveError = null;
            _saveRetryTimer.Stop();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LastSaveError = exception.Message;
            if (!_isExiting)
            {
                _saveRetryTimer.Start();
                if (previousError is null)
                {
                    Notify("修改尚未保存", "写入本地数据失败。修改仍在内存中，程序将每 15 秒重试，请勿强制退出。");
                }
            }
        }

        if (previousError != LastSaveError)
        {
            SaveStatusChanged?.Invoke(this, EventArgs.Empty);
        }
        return !HasUnsavedChanges;
    }

    public void HideNoteFromDesktop(StickyNote note)
    {
        note.DesktopVisible = false;
        note.UpdatedAt = DateTime.Now;
        SaveAndRefresh();
        RefreshDesktopNotes();
    }

    public void PersistNotePosition(StickyNote note, double left, double top)
    {
        note.DesktopLeft = left;
        note.DesktopTop = top;
        note.HasSavedPosition = true;
        PersistState();
    }

    public void PersistNoteLayout(StickyNote note, double left, double top, double width, double height, string content)
    {
        note.DesktopLeft = left;
        note.DesktopTop = top;
        note.DesktopWidth = width;
        note.DesktopHeight = height;
        note.HasSavedPosition = true;
        if (note.Content != content)
        {
            note.Content = content;
            note.UpdatedAt = DateTime.Now;
        }
        PersistState();
    }

    public void UpdateNoteContent(StickyNote note, string content)
    {
        if (note.Content == content)
        {
            return;
        }

        note.Content = content;
        note.UpdatedAt = DateTime.Now;
        PersistState();
    }

    public void ToggleAlwaysOnTop()
    {
        State.Settings.WidgetAlwaysOnTop = !State.Settings.WidgetAlwaysOnTop;
        if (WidgetWindow is not null)
        {
            WidgetWindow.Topmost = ShouldFloatOnTop;
        }

        SaveAndRefresh();
    }

    public void ToggleStartWithWindows()
    {
        var enabled = !State.Settings.StartWithWindows;
        try
        {
            ApplyStartWithWindows(enabled);
            State.Settings.StartWithWindows = enabled;
            PersistState();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            ShowError($"无法更新开机启动设置。\n{exception.Message}");
        }
    }

    public bool TrySavePendingChanges()
    {
        foreach (var noteWindow in _noteWindows.Values.ToList())
        {
            noteWindow.FlushPendingChanges();
        }
        return PersistState();
    }

    public void RequestExit()
    {
        if (!TrySavePendingChanges())
        {
            ShowError($"尚有修改未保存，已取消退出。\n请检查磁盘空间、数据目录权限或文件占用后重试。\n{DataFilePath}\n{LastSaveError}");
            return;
        }
        _isExiting = true;
        Application.Current.Shutdown();
    }

    public void ConfirmAndRequestExit(Window? owner = null)
    {
        owner ??= Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
            ?? (WidgetWindow?.IsVisible == true ? WidgetWindow : ManagementWindow?.IsVisible == true ? ManagementWindow : null);
        const string message = "确定退出Desk Todo吗？\n退出前会再次保存事项与便签；保存失败时将取消退出。";
        var result = owner is null
            ? ThemedMessageBox.Show(message, "退出Desk Todo", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : ThemedMessageBox.Show(owner, message, "退出Desk Todo", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (result == MessageBoxResult.Yes)
        {
            RequestExit();
        }
    }

    public void Dispose()
    {
        if (ReferenceEquals(ThemedWindows.Settings, _themeSettings))
        {
            ThemedWindows.Settings = _previousThemeSettings;
        }
        DisposeWorkspaceTools();
        _isExiting = true;
        SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
        _reminderTimer.Stop();
        _reminderPlayback.Dispose();
        _saveRetryTimer.Stop();
        foreach (var noteWindow in _noteWindows.Values.ToList())
        {
            noteWindow.CloseForRuntime();
        }

        _noteWindows.Clear();
        if (_stateLoaded)
        {
            PersistState();
        }
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        _trayMenu?.Dispose();
        _trayMenu = null;
        _trayAppIcon?.Dispose();
        _trayAppIcon = null;

        try
        {
            _activateEvent.Set();
        }
        catch
        {
            // The watcher thread may already have exited.
        }

        _activateEvent.Dispose();
    }

    private void SetDialogOwner(Window dialog)
    {
        ThemedWindows.Prepare(dialog);
        dialog.Icon = ManagementWindow?.Icon ?? WidgetWindow?.Icon;
        var activeWindow = Application.Current.Windows.OfType<Window>()
            .FirstOrDefault(window => window.IsActive && window != dialog);
        if (activeWindow is not null)
        {
            dialog.Owner = activeWindow;
        }
        else if (ManagementWindow?.IsVisible == true)
        {
            dialog.Owner = ManagementWindow;
        }
        else if (WidgetWindow?.IsVisible == true)
        {
            dialog.Owner = WidgetWindow;
        }

        dialog.Topmost = WidgetWindow?.IsVisible == true && WidgetWindow.Topmost;
    }

    private void CreateTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Text = "Desk Todo",
            Visible = false
        };

        _trayMenu = new Forms.ContextMenuStrip
        {
            Font = new Drawing.Font("Microsoft YaHei UI", 9.5F),
            AutoSize = true
        };
        _trayMenu.Items.Add("打开管理面板", null, (_, _) => RunOnUi(ShowManagementWindow));
        _trayMenu.Items.Add("显示 / 隐藏悬浮窗", null, (_, _) => RunOnUi(ToggleWidget));
        _trayMenu.Items.Add("＋ 新建待办", null, (_, _) => RunOnUi(CreateTask));
        _trayMenu.Items.Add("＋ 新建便签", null, (_, _) => RunOnUi(CreateNote));
        var reminderItem = _trayMenu.Items.Add("待处理提醒", null, (_, _) => RunOnUi(() => PresentReminders()));
        _trayMenu.Items.Add(new Forms.ToolStripSeparator());
        _trayMenu.Items.Add("外观与显示…", null, (_, _) => RunOnUi(OpenAppearanceSettings));
        var topmostItem = new Forms.ToolStripMenuItem("始终置顶", null, (_, _) => RunOnUi(ToggleAlwaysOnTop));
        _trayMenu.Items.Add(topmostItem);
        var startupItem = new Forms.ToolStripMenuItem("开机启动", null, (_, _) => RunOnUi(ToggleStartWithWindows));
        _trayMenu.Items.Add(startupItem);
        _trayMenu.Items.Add("备份与恢复…", null, (_, _) => RunOnUi(ShowDataTools));
        var retryItem = _trayMenu.Items.Add("重试保存", null, (_, _) => RunOnUi(() => PersistState()));
        _trayMenu.Items.Add("重置字体与透明度", null, (_, _) => RunOnUi(RestoreReadableAppearance));
        _trayMenu.Items.Add(new Forms.ToolStripSeparator());
        _trayMenu.Items.Add("退出Desk Todo", null, (_, _) => RunOnUi(() => ConfirmAndRequestExit()));
        _trayMenu.Opening += (_, _) => { topmostItem.Checked = State.Settings.WidgetAlwaysOnTop; startupItem.Checked = State.Settings.StartWithWindows;
            retryItem.Visible = HasUnsavedChanges; reminderItem.Visible = State.ReminderInbox.Count > 0;
            reminderItem.Text = $"待处理提醒（{State.ReminderInbox.Count}）"; RefreshTrayAppearance(); };
        _trayIcon.ContextMenuStrip = _trayMenu;
        _trayIcon.DoubleClick += (_, _) => RunOnUi(ShowManagementWindow);
        _trayIcon.BalloonTipClicked += (_, _) => RunOnUi(() => { if (State.ReminderInbox.Count > 0) PresentReminders(); else ShowManagementWindow(); });
        RefreshTrayAppearance(force: true);
        _trayIcon.Visible = true;
    }

    private void RefreshTrayAppearance(bool force = false)
    {
        if (_trayIcon is null)
        {
            return;
        }

        var settings = State.Settings;
        var trayText = $"桌面待办 · {State.Tasks.Count(t => !t.IsDeleted && !t.IsCompleted)} 项未完成";
        _trayIcon.Text = trayText.Length <= 63 ? trayText : trayText[..63];
        var appearanceKey = $"{settings.WidgetTheme}|{settings.WidgetTextColor}|{settings.WidgetCustomTextColor}|{settings.MenuTextColor}|{settings.MenuFontFamily}|{settings.MenuFontSize}|{settings.MenuBold}|{settings.MenuItalic}";
        if (!force && string.Equals(_trayAppearanceKey, appearanceKey, StringComparison.Ordinal))
        {
            return;
        }

        var theme = WidgetThemeCatalog.GetTheme(settings.WidgetTheme);
        var selectedMenu = WidgetThemeCatalog.TryNormalizeTextColor(settings.MenuTextColor, out _, out var selectedMenuColor) ? selectedMenuColor : System.Windows.Media.Color.FromRgb(36,52,75);
        var text = new WidgetTextDefinition(selectedMenu,selectedMenu,selectedMenu);
        var icon = AppIconFactory.CreateTrayIcon(theme, text.Primary);
        _trayIcon.Icon = icon;
        _trayAppIcon?.Dispose();
        _trayAppIcon = icon;

        if (_trayMenu is not null)
        {
            var menuColor = WidgetThemeCatalog.TryNormalizeTextColor(settings.MenuTextColor, out _, out var chosen) ? chosen : System.Windows.Media.Color.FromRgb(36, 52, 75);
            AppIconFactory.ApplyTrayMenuTheme(_trayMenu, theme, new(menuColor, menuColor, menuColor));
            var oldFont = _trayMenu.Font;
            _trayMenu.Font = new Drawing.Font(TypographySettings.Family(settings.MenuFontFamily).Source.Split(',')[0], (float)TypographySettings.Size(settings.MenuFontSize),
                (settings.MenuBold ? Drawing.FontStyle.Bold : Drawing.FontStyle.Regular) | (settings.MenuItalic ? Drawing.FontStyle.Italic : Drawing.FontStyle.Regular), Drawing.GraphicsUnit.Pixel);
            if (!ReferenceEquals(oldFont, Forms.Control.DefaultFont)) oldFont.Dispose();
        }

        var windowIcon = AppIconFactory.CreateWindowIcon(theme, text.Primary);
        if (ManagementWindow is not null)
        {
            ManagementWindow.Icon = windowIcon;
        }
        if (WidgetWindow is not null)
        {
            WidgetWindow.Icon = windowIcon;
        }

        _trayAppearanceKey = appearanceKey;
    }

    private void CheckReminders()
    {
        UpdateReminderHighlights();
        var today = DateTime.Today;
        if (today != _lastReminderDay)
        {
            _lastReminderDay = today;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        var now = DateTime.Now;
        var due = State.Tasks.Where(task=>!task.IsDeleted && !task.IsCompleted && ((task.ReminderAt.HasValue && task.ReminderAt.Value<=now && !task.ReminderSent) || ReminderSchedule.NeedsDelivery(task,State,now))).ToList();
        if(due.Count==0)return;
        foreach (var task in due) if (!State.ReminderInbox.Contains(task.Id)) State.ReminderInbox.Add(task.Id);
        StateChanged?.Invoke(this, EventArgs.Empty);
        if (!PresentReminders()) return;
        foreach(var task in due) {
            RecordActivity(task, "显示提醒");
            if(task.ReminderAt.HasValue && task.ReminderAt.Value<=now)task.ReminderSent=true;
            if(ReminderSchedule.IsDue(task,State.Settings.Reminders,now))State.DueReminderDeliveries[task.Id]=ReminderSchedule.DueAt(task,State.Settings.Reminders)!.Value;
        }
        var title=due.Count==1?due[0].Title:$"{due.Count} 项待办已到提醒时间";
        if (!_enableSystemIntegration || !DesktopNotifications.TryShow(due.Select(task => (task.Title, task.Id)).ToArray()))
            Notify("待办提醒",title);
        Announce("待办提醒："+title,due[0].Id);
        _reminderPlayback.Show(State.Settings.Reminders,title);
        SaveAndRefresh();
    }

    private void UpdateReminderHighlights()
    {
        var options = State.Settings.Reminders;
        var color = WidgetThemeCatalog.TryNormalizeTextColor(options.HighlightColor, out _, out var parsed) ? parsed : System.Windows.Media.Color.FromRgb(165, 31, 61);
        if (_cachedReminderHighlightColor != color || !Application.Current.Resources.Contains("ReminderTextBrush"))
        {
            var brush = new System.Windows.Media.SolidColorBrush(color);
            brush.Freeze();
            Application.Current.Resources["ReminderTextBrush"] = brush;
            _cachedReminderHighlightColor = color;
        }
        var now = DateTime.Now;
        foreach (var task in State.Tasks) task.IsReminderHighlighted = options.Highlight && ReminderSchedule.IsDue(task, options, now);
    }

    public void StopReminder() => _reminderPlayback.Stop();

    private void Notify(string title, string message)
    {
        try
        {
            _trayIcon?.ShowBalloonTip(8000, title, message, Forms.ToolTipIcon.Info);
        }
        catch
        {
            // The task remains visible in the widget even when Windows suppresses a balloon notification.
        }
    }

    private void RunOnUi(Action action)
    {
        if (Application.Current.Dispatcher.CheckAccess())
        {
            action();
            return;
        }

        Application.Current.Dispatcher.Invoke(action);
    }

    private void WatchActivationRequests()
    {
        while (!_isExiting)
        {
            try
            {
                if (!_activateEvent.WaitOne(TimeSpan.FromMilliseconds(400)))
                {
                    continue;
                }

                if (_isExiting)
                {
                    break;
                }

                RunOnUi(() =>
                {
                    SetWidgetVisibility(true);
                    WidgetWindow?.Activate();
                });
            }
            catch (ObjectDisposedException)
            {
                break;
            }
        }
    }

    private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General
            || !string.Equals(State.Settings.WidgetTheme, "system", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        RunOnUi(() =>
        {
            ApplyResourcesIfChanged(force: true);
            RefreshTrayAppearance(force: true);
            StateChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private void SystemEvents_DisplaySettingsChanged(object? sender, EventArgs e)
        => RunOnUi(() =>
        {
            WidgetWindow?.RepositionToVisibleDesktop();
            foreach (var noteWindow in _noteWindows.Values.ToList())
            {
                noteWindow.RepositionToVisibleDesktop();
            }
        });

    public static bool TrySignalRunningInstance()
    {
        try
        {
            using var handle = EventWaitHandle.OpenExisting(ActivateEventName);
            handle.Set();
            return true;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }

    private void ApplyStartWithWindows(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true)
                        ?? Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (enabled)
        {
            var executable = Environment.ProcessPath
                             ?? Process.GetCurrentProcess().MainModule?.FileName
                             ?? throw new InvalidOperationException("无法确定当前程序路径。");
            key.SetValue(AutoStartValueName, $"\"{executable}\"");
        }
        else if (key.GetValue(AutoStartValueName) is not null)
        {
            key.DeleteValue(AutoStartValueName, throwOnMissingValue: false);
        }
    }

    private static string NormalizeShortcutTarget(string target)
    {
        var trimmed = target.Trim().Trim('"');
        if (trimmed.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            return "https://" + trimmed;
        }

        return trimmed;
    }

    private static void ShowError(string message)
        => ThemedMessageBox.Show(message, "Desk Todo", MessageBoxButton.OK, MessageBoxImage.Warning);
}
