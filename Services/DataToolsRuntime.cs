using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    public void OpenDataFolder()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(DataFilePath)!); Process.Start(new ProcessStartInfo(Path.GetDirectoryName(DataFilePath)!) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Announce("无法打开数据目录：" + ex.Message); }
    }
    public void ShowDataTools()
    {
        var window = new Window { Title = "完整数据迁移与备份", Width = 490, Height = 430, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        SetDialogOwner(window); window.SetResourceReference(Window.BackgroundProperty, "AppBackgroundBrush"); window.SetResourceReference(Window.ForegroundProperty, "TextBrush");
        var panel = new StackPanel { Margin = new Thickness(22) }; window.Content = panel;
        panel.Children.Add(new TextBlock { Text = "换版本或换电脑：先导出完整数据，再在新版中导入。\nJSON 包含全部作业单与只追加事件、进件记录、个人事项（含已完成和回收站）、便签、快捷入口、提醒记录、历史、设置和编辑草稿。\n外部快捷目标、自定义图标及提醒媒体保留文件路径，换电脑时请一并复制这些文件。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        void Add(string label, Action action) { var button = new Button { Content = label, Margin = new Thickness(0, 0, 0, 10) }; button.Click += (_, _) => action(); panel.Children.Add(button); }
        Add("导出完整数据…", () => ExportWorkspace(window));
        Add("导入完整数据…", () => { if (ImportWorkspace(window)) window.Close(); });
        Add("导出作业台账 (CSV / Markdown)…", () => ExportJobLedger(window));
        Add("追加事项 CSV…", () => AppendItems(window));
        Add("查看仪式模板", () => ShowRituals(window));
        Add("打开本地数据与备份目录", OpenDataFolder);
        window.Loaded += (_, _) => DesktopLayout.FitDialog(window); window.ShowDialog();
    }
    public void ExportWorkspace(Window owner)
    {
        var picker = new SaveFileDialog { Title = "导出完整数据（用于新版迁移 / 备份）", FileName = $"桌面待办-完整数据-{DateTime.Now:yyyyMMdd-HHmmss}.json", Filter = "桌面待办完整数据 (*.json)|*.json", AddExtension = true };
        if (picker.ShowDialog(owner) != true) return;
        try
        {
            // Flush note edits first; an alternate export path can still rescue
            // the in-memory workspace when its usual data directory is unwritable.
            TrySavePendingChanges();
            AppDataStore.Export(State, picker.FileName);
            var jobNote = State.Jobs.Count > 0 || State.Intake.Count > 0
                ? $"、{State.Jobs.Count} 张作业单（{State.Events.Count} 条事件）"
                : "";
            ThemedMessageBox.Show(owner, $"已导出全部数据：{State.Tasks.Count} 项事项{jobNote}、{State.Notes.Count} 张便签、{State.Shortcuts.Count} 个快捷入口，以及设置、历史、提醒和草稿。\n在新版的“设置 → 事项与数据 → 导入完整数据”中选择此文件即可。\n\n外部快捷目标、图标和提醒媒体保留原路径。", "完整数据导出成功");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ThemedMessageBox.Show(owner, ex.Message, "导出失败"); }
    }

    public bool ImportWorkspace(Window owner)
    {
        var picker = new OpenFileDialog { Title = "导入旧版完整数据 / JSON 备份", Filter = "桌面待办完整数据 / 备份 (*.json)|*.json", CheckFileExists = true };
        if (picker.ShowDialog(owner) != true) return false;
        return ImportWorkspace(picker.FileName,
            imported =>
            {
                var jobNote = imported.Jobs.Count > 0 || imported.Intake.Count > 0
                    ? $"、{imported.Jobs.Count} 张作业单（{imported.Events.Count} 条事件）"
                    : "";
                return ThemedMessageBox.Show(owner, $"导入 {imported.Tasks.Count} 项事项{jobNote}、{imported.Notes.Count} 张便签、{imported.Shortcuts.Count} 个快捷入口，以及设置、历史、提醒和草稿？\n\n导入将替换当前数据，而非合并。当前数据会自动另存为导入前备份。", "确认导入完整数据", MessageBoxButton.YesNo) == MessageBoxResult.Yes;
            },
            (message, title) => ThemedMessageBox.Show(owner, message, title));
    }

    // The UI and isolated regressions share validation, confirmation and restore ordering.
    internal bool ImportWorkspace(string path, Func<Models.AppState, bool> confirm, Action<string, string> notify)
    {
        try
        {
            var imported = AppDataStore.ReadBackup(path);
            if (!confirm(imported)) return false;
            RestoreWorkspace(imported);
            notify("完整数据已导入，可继续使用。导入前的数据已自动备份到本地数据目录。", "导入完成");
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        { notify(ex.Message, "导入失败，当前数据已保留"); return false; }
    }
    internal void RestoreWorkspace(Models.AppState imported)
    {
        if (!TrySavePendingChanges()) throw new IOException("当前修改尚未保存，请先解决保存错误。");
        var backup = Path.Combine(Path.GetDirectoryName(DataFilePath)!, $"before-restore-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
        AppDataStore.Export(State, backup);
        imported.Settings.StartWithWindows = State.Settings.StartWithWindows;
        foreach (var note in _noteWindows.Values.ToArray()) note.CloseForRuntime();
        try { _store.Save(imported); } catch { RefreshDesktopNotes(); throw; }
        StopReminder();
        foreach (var detail in _detailWindows.Values.ToArray()) detail.Close();
        foreach (var jobDetail in _jobDetailWindows.Values.ToArray()) jobDetail.Close();
        WidgetWindow?.DiscardEditorsForRestore();
        ClearFocusSession();
        State = imported; _undoStack.Clear(); RegisterQuickCaptureHotkey();
        WidgetWindow?.RestoreQuickDraft();
        // The imported workspace is already on disk. A second write would rotate away the prior workspace.
        RefreshWorkspace(); RefreshDesktopNotes(); Announce("完整数据已导入，导入前的数据已自动备份。");
        if (State.ReminderInbox.Count > 0) PresentReminders();
    }

    public void AppendItems(Window owner)
    {
        var picker = new OpenFileDialog { Title = "追加事项（不会替换现有待办）", Filter = "CSV (*.csv)|*.csv", CheckFileExists = true };
        if (picker.ShowDialog(owner) != true) return;
        try
        {
            var preview = ItemImport.Parse(File.ReadAllText(picker.FileName));
            var message = $"将追加 {preview.Rows.Count} 条，跳过 {preview.Skipped} 行。现有事项不会删除。来源文件名会写进备注。\n\n这不是完整 JSON 导入。完整导入仍会替换当前数据。";
            if (ThemedMessageBox.Show(owner, message, "确认追加", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            var name = Path.GetFileName(picker.FileName);
            foreach (var row in preview.Rows)
            {
                State.Tasks.Add(new Models.TodoTask
                {
                    Title = row.Title,
                    DueDate = row.Due,
                    Notes = string.IsNullOrEmpty(row.Note) ? "来源：" + name : row.Note + "\n来源：" + name
                });
            }
            SaveAndRefresh();
            ThemedMessageBox.Show(owner, $"已追加 {preview.Rows.Count} 条。", "追加完成");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ThemedMessageBox.Show(owner, ex.Message, "追加失败"); }
    }

    public void ShowRituals(Window owner)
    {
        var text = string.Join("\n", RitualTemplates.Lines) + "\n\n" + RitualTemplates.Notice;
        if (ThemedMessageBox.Show(owner, text + "\n\n写入这四条待办？日期不会从 PM-HS 自动出现。", "仪式模板", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        foreach (var line in RitualTemplates.Lines)
            State.Tasks.Add(new Models.TodoTask { Title = line, Notes = RitualTemplates.Notice });
        SaveAndRefresh();
    }
}
