using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private bool _scheduleOpen;
    private Guid? _scheduleTaskId;
    private int _slotMinutes = 30;

    internal void ShowDaySchedule()
    {
        _returnCaptureFocus = null;
        _quickOpen = _settingsOpen = _shortcutsOpen = false;
        _scheduleOpen = true;
        _runtime.SetWidgetVisibility(true);
        SetCalendarMode(true, CalendarView.Day, DateTime.Today);
        Activate();
    }

    private void AddDaySchedule(DateTime day)
    {
        var active = _runtime.State.Tasks.Where(t => !t.IsDeleted && !t.IsCompleted).ToList();
        var planned = active.Where(t => t.Plan?.Date == day)
            .OrderBy(t => t.Plan!.StartMinute ?? int.MaxValue).ThenBy(t => t.Plan!.Order).ToList();
        var minutes = planned.Where(t => t.Plan!.StartMinute.HasValue).Sum(t => (long)t.Plan!.Minutes);
        CalendarPanel.Children.Add(Body($"工作计划 · {planned.Count} 项 · 已排 {minutes} 分钟", true));
        foreach (var task in planned)
        {
            var plan = task.Plan!;
            var row = new DockPanel();
            if (plan.StartMinute.HasValue)
            {
                var clear = CalendarButton("取消时段", () => _runtime.SetDayPlan(task, day, null, 30));
                DockPanel.SetDock(clear, Dock.Right);
                row.Children.Add(clear);
            }
            var block = CalendarButton($"{plan.TimeLabel} · {task.Title}", () => _runtime.ShowTaskDetails(task));
            block.ToolTip = "点击查看详情；拖到半小时时间格可调整时段，拖到日视图前后翻页箭头可移到另一日";
            EnablePlanDrag(block, task);
            row.Children.Add(block);
            CalendarPanel.Children.Add(row);
        }

        var scheduler = new Expander { Header = "安排 / 移动工作时段…", IsExpanded = _scheduleOpen };
        void Populate()
        {
            if (scheduler.Content is null) scheduler.Content = BuildTimeSlots(day, active);
        }
        scheduler.Expanded += (_, _) => { _scheduleOpen = true; Populate(); };
        scheduler.Collapsed += (_, _) => _scheduleOpen = false;
        if (_scheduleOpen) Populate();
        CalendarPanel.Children.Add(scheduler);

        if (_runtime.State.Settings.WorkspaceMode == "personal") return;
        var windows = _runtime.State.Jobs.Where(job => (job.WindowStart.HasValue || job.WindowEnd.HasValue)
            && ExceptionStripCalculator.InWindow(job, day) && !JobPhase.IsLanded(_runtime.State.Events, job.Id)).ToList();
        if (windows.Count == 0) return;
        var labels = new StackPanel();
        foreach (var job in windows)
            labels.Children.Add(CalendarButton($"{JobText.Label(job)} · {JobText.FormatDay(job.WindowStart)} 至 {JobText.FormatDay(job.WindowEnd)}",
                () => _runtime.ShowJobDetails(job.Id)));
        CalendarPanel.Children.Add(new Expander { Header = $"作业交付窗口 · {windows.Count} 单（不占工作时段）", Content = labels });
    }

    private UIElement BuildTimeSlots(DateTime day, List<TodoTask> active)
    {
        var panel = new StackPanel();
        if (active.Count == 0)
        {
            panel.Children.Add(Body("暂无可安排的待办，可用 ＋ 先记录。", false));
            return panel;
        }
        var tasks = active.OrderByDescending(t => t.Plan?.Date == day).ThenBy(t => t.Title).ToList();
        var picker = new ComboBox { ItemsSource = tasks, DisplayMemberPath = nameof(TodoTask.Title), MinHeight = 30,
            SelectedIndex = Math.Max(0, tasks.FindIndex(t => t.Id == _scheduleTaskId)), ToolTip = "选择要安排的待办" };
        AutomationProperties.SetName(picker, "排程待办");
        picker.SelectionChanged += (_, _) => _scheduleTaskId = (picker.SelectedItem as TodoTask)?.Id;
        var length = new ComboBox { ItemsSource = new[] { "30 分钟", "60 分钟" }, SelectedIndex = _slotMinutes == 60 ? 1 : 0,
            MinWidth = 80, Margin = new Thickness(5, 0, 0, 0), ToolTip = "工作时长" };
        AutomationProperties.SetName(length, "工作时长");
        length.SelectionChanged += (_, _) => _slotMinutes = length.SelectedIndex == 1 ? 60 : 30;
        var choices = new DockPanel();
        DockPanel.SetDock(length, Dock.Right);
        choices.Children.Add(length);
        choices.Children.Add(picker);
        panel.Children.Add(choices);
        panel.Children.Add(Body("点选起点，或拖入待办。已排时段拖动时保留原时长。", false));
        var grid = new UniformGrid { Columns = 4 };
        for (var minute = 0; minute < 1440; minute += 30)
        {
            var start = minute;
            var slot = CalendarButton(DayPlan.Clock(start), () =>
            {
                if (picker.SelectedItem is TodoTask selected)
                    _runtime.SetDayPlan(selected, day, start, _slotMinutes);
            });
            slot.Padding = new Thickness(2);
            slot.Tag = start;
            var occupied = active.FirstOrDefault(t => t.Plan is { StartMinute: { } s } p && p.Date == day && s <= start && start < s + p.Minutes);
            if (occupied is not null)
            {
                slot.Content += " · 已排";
                slot.ToolTip = occupied.Title;
            }
            AcceptTaskDrop(slot, task => _runtime.SetDayPlan(task, day, start, task.Plan?.StartMinute is null ? _slotMinutes : task.Plan.Minutes));
            grid.Children.Add(slot);
        }
        panel.Children.Add(grid);
        return panel;
    }

    private static void EnablePlanDrag(Button block, TodoTask task)
    {
        Point? origin = null;
        block.PreviewMouseLeftButtonDown += (_, e) => origin = e.GetPosition(block);
        block.PreviewMouseMove += (_, e) =>
        {
            if (origin is not { } from || e.LeftButton != MouseButtonState.Pressed) return;
            var delta = e.GetPosition(block) - from;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            origin = null;
            block.ReleaseMouseCapture();
            DragDrop.DoDragDrop(block, new DataObject(typeof(TodoTask), task), DragDropEffects.Move);
            e.Handled = true;
        };
    }
}
