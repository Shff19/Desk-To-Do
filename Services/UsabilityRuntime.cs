using DeskTodoWidget.Models;
using DeskTodoWidget.Views;
using System.Windows;
using System.Windows.Controls;

namespace DeskTodoWidget.Services;
public sealed partial class AppRuntime
{
    public string Notice { get; private set; } = "";
    public Guid? NoticeTaskId { get; private set; }
    internal event EventHandler? NoticeChanged;
    public bool CanUndoCompletion
    {
        get
        {
            if (_undoStack.Count == 0) return false;
            var top = _undoStack[^1];
            return top.CompletionTaskId is { } id
                && State.Tasks.Any(t => t.Id == id && !t.IsDeleted && t.IsCompleted && t.UpdatedAt == top.CompletionVersion && t.BeforeCompletion is not null);
        }
    }
    public void Announce(string message, Guid? taskId = null)
    {
        Notice = message; NoticeTaskId = taskId;
        NoticeChanged?.Invoke(this, EventArgs.Empty);
    }
    public void TrackCompletion(TodoTask task)
    {
        if (!task.IsCompleted || task.BeforeCompletion is null) return;
        if (_undoStack.Count > 0 && _undoStack[^1].CompletionTaskId == task.Id && _undoStack[^1].CompletionVersion == task.UpdatedAt)
        {
            Notice = "已完成：" + task.Title; NoticeTaskId = task.Id;
            return;
        }
        PushUndo(() => { }, "撤销完成", task.Id, task.UpdatedAt);
        Notice = "已完成：" + task.Title; NoticeTaskId = task.Id;
    }
    public void UndoCompletion()
    {
        if (!CanUndoCompletion)
        {
            if (_undoStack.Count > 0 && _undoStack[^1].CompletionTaskId.HasValue) _undoStack.RemoveAt(_undoStack.Count - 1);
            Announce("事项已被修改，无法撤销该次完成。");
            return;
        }
        UndoLastAction();
    }
    public void RestoreReadableAppearance()
    {
        var s = State.Settings;
        s.BackgroundOpacityPercent = 96; s.ContentOpacityPercent = 100; s.TextOpacityPercent = 100;
        s.MenuTextColor = "#24344B"; s.WidgetTextColor = "ice";
        s.MenuFontFamily = TypographySettings.DefaultFontFamily; s.MenuFontSize = 12; s.MenuBold = false; s.MenuItalic = false;
        s.TaskFontFamily = TypographySettings.DefaultFontFamily; s.TaskFontSize = 14; s.TaskBold = true; s.TaskItalic = false;
        s.KeepToolbarReadable = true;
        SaveAndRefresh(); Announce("已恢复清晰外观，任务和草稿保持不变。");
    }
    public void MoveFavorite(QuickShortcut shortcut, int delta)
    {
        EnsureFavoritesInitialized();
        var ids = State.Settings.FavoriteShortcutIds;
        var index = ids.IndexOf(shortcut.Id);
        var next = index + delta;
        if (index < 0 || next < 0 || next >= ids.Count) return;
        (ids[index], ids[next]) = (ids[next], ids[index]); SaveAndRefresh();
    }
    private void EnsureFavoritesInitialized()
    {
        if (State.Settings.ShortcutsInitialized || State.Settings.FavoriteShortcutIds.Count > 0) return;
        State.Settings.FavoriteShortcutIds = State.Shortcuts.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).Select(x=>x.Id).ToList();
        State.Settings.ShortcutsInitialized = true;
    }
}
