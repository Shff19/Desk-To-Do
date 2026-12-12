using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    private bool PresentReminders()
    {
        try
        {
            if (_reminderCenter is null)
            {
                _reminderCenter = new ReminderCenterWindow(this);
                _reminderCenter.Closed += (_, _) => _reminderCenter = null;
            }
            _reminderCenter.RefreshInbox();
            if (_reminderCenter is null) return false;
            _reminderCenter.Show();
            return _reminderCenter.IsVisible;
        }
        catch (InvalidOperationException exception) { Announce("提醒暂未显示，将自动重试：" + exception.Message); return false; }
    }
    private void CloseTaskReminder(Guid id)
    {
        if (State.ReminderInbox.Remove(id) && State.ReminderInbox.Count == 0) StopReminder();
    }
    public void DismissTaskReminder(TodoTask task)
    {
        CloseTaskReminder(task.Id); StopReminder(); RecordActivity(task, "确认提醒"); SaveAndRefresh();
    }
    public void SnoozeTask(TodoTask task, TimeSpan delay) => SnoozeTaskUntil(task, DateTime.Now.Add(delay));

    public DateTime TomorrowMorning()
    {
        var preferences = State.Settings.Reminders;
        var morning = DateTime.Today.AddDays(1).AddHours(preferences.DueHour).AddMinutes(preferences.DueMinute);
        return morning <= DateTime.Now ? morning.AddDays(1) : morning;
    }

    public void SnoozeTaskUntil(TodoTask task, DateTime when)
    {
        if (task.IsCompleted || task.IsDeleted) return;
        if (when <= DateTime.Now)
        {
            Announce("请选择一个还没到的时间。");
            return;
        }

        CloseTaskReminder(task.Id); StopReminder();
        // An early custom reminder and the deadline are independent unless the snooze spans both.
        if (ReminderSchedule.DueAt(task, State.Settings.Reminders) is { } due && due <= when)
            State.DueReminderDeliveries[task.Id] = due;
        task.ReminderAt = when; task.ReminderSent = false; task.UpdatedAt = DateTime.Now;
        RecordActivity(task, "稍后提醒", $"{task.ReminderAt:yyyy/M/d HH:mm}"); SaveAndRefresh();
    }

    public void HandleReminderCommand(string? argument)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (argument ?? string.Empty).Split(['&', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2)
            {
                fields[Uri.UnescapeDataString(pair[0])] = Uri.UnescapeDataString(pair[1]);
            }
        }

        fields.TryGetValue("action", out var action);
        fields.TryGetValue("id", out var idText);
        var task = Guid.TryParse(idText, out var id) ? State.Tasks.FirstOrDefault(item => item.Id == id) : null;
        SetWidgetVisibility(true);
        WidgetWindow?.Activate();
        switch (action)
        {
            case "complete" when task is { IsDeleted: false }:
                CloseTaskReminder(task.Id);
                StopReminder();
                if (!task.IsCompleted) ToggleTaskCompleted(task, true);
                break;
            case "hour" when task is not null:
                SnoozeTask(task, TimeSpan.FromHours(1));
                break;
            case "morning" when task is not null:
                SnoozeTaskUntil(task, TomorrowMorning());
                break;
            default:
                if (State.ReminderInbox.Count > 0) PresentReminders();
                break;
        }
    }
}
