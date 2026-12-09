using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private bool IsMyDay => !CalendarEnabled && _runtime.State.Settings.WidgetView == "myday";
    private bool _deadlinesOpen;
    private Guid? _dayCandidate;
    private sealed record DayCandidate(TodoTask Task, string Label);

    internal void ShowPersonalView(string view)
    {
        _personalOpen = true;
        _returnCaptureFocus = null;
        _quickOpen = _settingsOpen = _shortcutsOpen = false;
        _runtime.State.Settings.WidgetView = view;
        _runtime.State.Settings.WidgetProjectFilter = "";
        WidgetSearchBox.Clear();
        WidgetSearchPanel.Visibility = Visibility.Collapsed;
        _runtime.State.Settings.CalendarModeEnabled = false;
        _runtime.SetWidgetVisibility(true);
        _runtime.SaveAndRefresh();
        Activate();
    }

    private void AddPlanningActions(ContextMenu menu, TodoTask task)
    {
        if (task.IsCompleted || task.IsDeleted) return;
        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("加入我的今天", () => _runtime.PlanForDay(task, DateTime.Today));
        Add("安排到明天（保留截止日）", () => _runtime.PlanForDay(task, DateTime.Today.AddDays(1)));
        if (task.Plan is not null)
        {
            Add("在计划中上移", () => _runtime.MoveInDayPlan(task, -1));
            Add("在计划中下移", () => _runtime.MoveInDayPlan(task, 1));
            Add("移出工作计划", () => _runtime.ClearDayPlan(task));
        }
        if (task.NeedsTriage) Add("已整理，保留在全部待办", () => _runtime.FinishTriage(task));
        if (task.NextStep is not null) Add("完成整个待办", () => _runtime.ToggleTaskCompleted(task, true));
        menu.Items.Add(new Separator());
    }

    private void RefreshDayActions()
    {
        DayActionsPanel.Children.Clear();
        DayActionsPanel.Visibility = IsMyDay ? Visibility.Visible : Visibility.Collapsed;
        if (!IsMyDay) return;
        var today = DateTime.Today;
        var active = _runtime.State.Tasks.Where(task => !task.IsDeleted && !task.IsCompleted && task.ShowOnWidget).ToList();
        // A real deadline must still be visible if the user has picked a different project or plan.
        var due = active.Where(task => task.DueDate?.Date <= today).OrderBy(task => task.DueDate).ToList();
        if (due.Count > 0)
        {
            var deadlines = new Expander { Header = $"截止提示 · 今天 {due.Count(t => t.DueDate == today)} / 逾期 {due.Count(t => t.DueDate < today)}",
                IsExpanded = _deadlinesOpen, Margin = new Thickness(0, 3, 0, 5) };
            void Populate()
            {
                if (deadlines.Content is not null) return;
                var rows = new StackPanel();
                foreach (var task in due)
                    rows.Children.Add(CalendarButton($"{task.DueDate:M/d} · {task.Title}", () => _runtime.ShowTaskDetails(task)));
                deadlines.Content = rows;
            }
            deadlines.Expanded += (_, _) => { _deadlinesOpen = true; Populate(); };
            deadlines.Collapsed += (_, _) => _deadlinesOpen = false;
            if (_deadlinesOpen) Populate();
            DayActionsPanel.Children.Add(deadlines);
        }
        var candidates = ApplyWidgetNarrowing(active).Where(t => t.Plan?.Date != today)
            .OrderByDescending(t => TaskQueryService.IsDaySuggestion(t, today))
            .ThenBy(t => t.DueDate ?? DateTime.MaxValue).ThenBy(t => t.Title)
            .Select(t => new DayCandidate(t, (TaskQueryService.IsDaySuggestion(t, today) ? "建议 · " : "") + t.Title)).ToList();
        if (candidates.Count == 0)
        {
            if (!active.Any(t => t.Plan?.Date == today))
                DayActionsPanel.Children.Add(Body("今天还没有安排。可用 ＋ 记录待办，或从其他项目挑选。", false));
            return;
        }
        var picker = new ComboBox { MinHeight = 30, MinWidth = 100, ToolTip = "建议优先显示已开始、上次没做完或即将到期的任务，其余也可手选",
            ItemsSource = candidates, DisplayMemberPath = nameof(DayCandidate.Label), SelectedValuePath = nameof(DayCandidate.Task),
            SelectedIndex = Math.Max(0, candidates.FindIndex(c => c.Task.Id == _dayCandidate)) };
        picker.SelectionChanged += (_, _) => _dayCandidate = (picker.SelectedItem as DayCandidate)?.Task.Id;
        var add = CalendarButton("加入今天", () =>
        {
            if (picker.SelectedItem is DayCandidate candidate) _runtime.PlanForDay(candidate.Task, DateTime.Today);
        });
        var bar = new DockPanel();
        DockPanel.SetDock(add, Dock.Right);
        bar.Children.Add(add);
        bar.Children.Add(picker);
        DayActionsPanel.Children.Add(Body("挑选今天要推进的事（建议一到三件）", false));
        DayActionsPanel.Children.Add(bar);
    }
}
