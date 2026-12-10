using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private DateTime _calendarDate = DateTime.Today;
    private DateTime? _selectedCalendarDay;
    private DateTime CalendarListDate => _selectedCalendarDay ?? _calendarDate;
    private CalendarView CalendarListView => _selectedCalendarDay.HasValue ? CalendarView.Day : CurrentCalendarView;
    private int _calendarVisibleLimit = 50;
    private bool CalendarEnabled => _runtime.State.Settings.CalendarModeEnabled;
    private CalendarView CurrentCalendarView => CalendarLayout.Parse(_runtime.State.Settings.CalendarViewMode);

    public void ShowCalendarMode() => SetCalendarMode(true, CurrentCalendarView);

    internal void SetCalendarMode(bool enabled, CalendarView view, DateTime? date = null)
    {
        // Draft values have already been captured by ConnectInlineDraft. Keep them in
        // the draft store, but do not pin an out-of-range editor into the new period.
        var saveDraft = _draftTimer.IsEnabled;
        var changedMode = CalendarEnabled != enabled || CurrentCalendarView != view;
        _draftTimer.Stop(); _editingTaskId = null; _inlineTaskEditor = null;
        _runtime.State.Settings.CalendarModeEnabled = enabled;
        _runtime.State.Settings.CalendarViewMode = view.ToString();
        if (date.HasValue) _calendarDate = date.Value.Date;
        _selectedCalendarDay = null;
        _calendarVisibleLimit = 50;
        if (changedMode) _runtime.SaveAndRefresh();
        else
        {
            if (saveDraft) _runtime.PersistState();
            Refresh();
        }
        TaskListScroll.ScrollToTop();
    }

    internal TodoTask[] CalendarTasks()
        => CalendarLayout.Tasks(_runtime.State.Tasks, CalendarListDate, CalendarListView).ToArray();

    internal void SelectCalendarDay(DateTime date)
    {
        var saveDraft = _draftTimer.IsEnabled;
        _draftTimer.Stop(); _editingTaskId = null; _inlineTaskEditor = null;
        _selectedCalendarDay = _selectedCalendarDay == date.Date ? null : date.Date;
        _calendarVisibleLimit = 50;
        if (saveDraft) _runtime.PersistState();
        Refresh();
        TaskListScroll.ScrollToTop();
    }

    internal void ToggleCalendarModeFromCommand()
        => SetCalendarMode(!CalendarEnabled, CurrentCalendarView);

    private void CalendarMode_Click(object sender, RoutedEventArgs e)
        => SetCalendarMode(!CalendarEnabled, CurrentCalendarView);

    private void ExportRange_Click(object sender, RoutedEventArgs e)
        => _runtime.ChooseCalendarExport(this, CalendarListDate, CalendarEnabled ? CalendarListView : CalendarView.All);

    private Button CalendarButton(string label, Action action)
    {
        var button = new Button { Content = label, Style = (Style)FindResource("PanelButton"), Margin = new Thickness(2), Padding = new Thickness(8, 6, 8, 6) };
        button.Click += (_, _) => action(); return button;
    }

    private void RefreshCalendar()
    {
        CalendarPanel.Visibility = CalendarEnabled ? Visibility.Visible : Visibility.Collapsed;
        FilterExpander.Visibility = CalendarEnabled ? Visibility.Collapsed : Visibility.Visible;
        WidgetSummaryCard.Visibility = !CalendarEnabled && _runtime.State.Settings.WidgetSummaryVisible ? Visibility.Visible : Visibility.Collapsed;
        CalendarModeButton.SetResourceReference(BackgroundProperty, CalendarEnabled ? "WidgetHighlightBrush" : "WidgetControlBrush");
        CalendarModeButton.ToolTip = CalendarEnabled ? "返回待办列表" : "切换到日历模式";
        System.Windows.Automation.AutomationProperties.SetItemStatus(CalendarModeButton, CalendarEnabled ? "日历模式" : "待办列表");
        CalendarPanel.Children.Clear();
        if (!CalendarEnabled) return;
        var view = CurrentCalendarView;
        var title = new TextBlock { Text = "日历模式", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 4, 0, 8) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        CalendarPanel.Children.Add(title);
        var modes = new WrapPanel();
        foreach (var mode in Enum.GetValues<CalendarView>())
        {
            var button = CalendarButton(CalendarLayout.Name(mode), () => SetCalendarMode(true, mode));
            button.FontWeight = mode == view ? FontWeights.Bold : FontWeights.Normal;
            if (mode == view) button.SetResourceReference(BackgroundProperty, "WidgetHighlightBrush");
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, mode == view ? "已选中" : "未选中");
            modes.Children.Add(button);
        }
        var export = CalendarButton("导出…", () => _runtime.ChooseCalendarExport(this, CalendarListDate, CalendarListView));
        export.Name = "CalendarExportButton";
        export.ToolTip = "默认导出" + CalendarLayout.Label(CalendarListDate, CalendarListView) + "，也可选择其他范围";
        modes.Children.Add(export);
        CalendarPanel.Children.Add(modes);
        var navigation = new DockPanel { Margin = new Thickness(0, 6, 0, 8) };
        if (view != CalendarView.All)
        {
            var back = CalendarButton("‹", () => SetCalendarMode(true, view, CalendarLayout.Move(_calendarDate, view, -1)));
            back.ToolTip = "上一" + CalendarLayout.Name(view); DockPanel.SetDock(back, Dock.Left); navigation.Children.Add(back);
            var next = CalendarButton("›", () => SetCalendarMode(true, view, CalendarLayout.Move(_calendarDate, view, 1)));
            next.ToolTip = "下一" + CalendarLayout.Name(view); DockPanel.SetDock(next, Dock.Right); navigation.Children.Add(next);
            var today = CalendarButton("今天", () => SetCalendarMode(true, view, DateTime.Today));
            DockPanel.SetDock(today, Dock.Right); navigation.Children.Add(today);
            if (view == CalendarView.Day)
            {
                back.ToolTip = "前一天；拖入待办可安排到前一天";
                next.ToolTip = "后一天；拖入待办可安排到后一天";
                AcceptTaskDrop(back, task => _runtime.PlanForDay(task, CalendarLayout.Move(_calendarDate, view, -1)));
                AcceptTaskDrop(next, task => _runtime.PlanForDay(task, CalendarLayout.Move(_calendarDate, view, 1)));
            }
        }
        var heading = new TextBlock { Text = CalendarLayout.Label(_calendarDate, view), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 6, 0) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush"); navigation.Children.Add(heading);
        CalendarPanel.Children.Add(navigation);

        var tasks = CalendarTasks();
        if (view == CalendarView.Day) AddDaySchedule(_calendarDate.Date);
        if (view is CalendarView.Week or CalendarView.Month or CalendarView.Quarter or CalendarView.Year)
        {
            var monthly = view is CalendarView.Quarter or CalendarView.Year;
            var grid = new UniformGrid { Columns = monthly ? 3 : 7 };
            if (!monthly)
                foreach (var label in new[] { "一", "二", "三", "四", "五", "六", "日" })
                {
                    var weekday = new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 6) };
                    weekday.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush"); grid.Children.Add(weekday);
                }
            var counts = CalendarLayout.Tasks(_runtime.State.Tasks, _calendarDate, view).Where(t => TaskExport.DateOf(t).HasValue).GroupBy(t => TaskExport.DateOf(t)!.Value).ToDictionary(g => g.Key, g => g.Count());
            var planCounts = _runtime.State.Tasks.Where(t => !t.IsCompleted && !t.IsDeleted && t.Plan is not null)
                .GroupBy(t => t.Plan!.Date).ToDictionary(g => g.Key, g => g.Count());
            foreach (var date in CalendarLayout.Days(_calendarDate, view))
            {
                var count = monthly ? counts.Where(kv => kv.Key.Year == date.Year && kv.Key.Month == date.Month).Sum(kv => kv.Value) : counts.GetValueOrDefault(date);
                var label = monthly ? $"{date.Month}月" : date.Day.ToString();
                if (!monthly && date == DateTime.Today) label += "·今";
                if (!monthly && planCounts.TryGetValue(date, out var planCount)) label += $" · 计划{planCount}";
                var button = CalendarButton(label + (count > 0 ? $"\n{count}项" : "\n—"), () =>
                {
                    if (monthly) SetCalendarMode(true, CalendarView.Month, date);
                    else SelectCalendarDay(date);
                });
                button.Tag = date;
                button.Padding = new Thickness(2, 6, 2, 6); button.FontSize = 11;
                button.ToolTip = monthly ? $"查看{date:yyyy年M月}，共 {count} 项" : $"查看{date:yyyy年M月d日}，共 {count} 项。把待办拖到这个日期格会修改截止日";
                if (!monthly && !(view == CalendarView.Month && date.Month != _calendarDate.Month))
                {
                    AcceptTaskDrop(button, task => _runtime.RescheduleDueDate(task, date));
                }
                if (!monthly && view == CalendarView.Month && date.Month != _calendarDate.Month)
                    button.Visibility = Visibility.Hidden; // Leading/trailing cells are outside this export range.
                if (!monthly && date == (_selectedCalendarDay ?? _calendarDate)) button.SetResourceReference(BackgroundProperty, "WidgetHighlightBrush");
                grid.Children.Add(button);
            }
            CalendarPanel.Children.Add(grid);
        }
        if (_selectedCalendarDay is { } selected && view is CalendarView.Week or CalendarView.Month)
            CalendarPanel.Children.Add(CalendarButton("打开所选日的工作时段", () => SetCalendarMode(true, CalendarView.Day, selected)));
        var scope = _selectedCalendarDay.HasValue ? $"{_selectedCalendarDay:M月d日}（再次点选恢复本范围）" : "本范围";
        var dragHint = view is CalendarView.Week or CalendarView.Month ? " · 拖到日期格修改截止日" : "";
        var summary = new TextBlock { Text = $"{scope} {tasks.Length} 项 · {tasks.Count(t => !t.IsCompleted)} 项未完成{dragHint}", TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(2, 8, 0, 2) };
        summary.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush"); CalendarPanel.Children.Add(summary);
    }

    private static void AcceptTaskDrop(Button button, Action<TodoTask> drop)
    {
        button.AllowDrop = true;
        button.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(typeof(TodoTask))) return;
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        };
        button.Drop += (_, e) =>
        {
            if (e.Data.GetData(typeof(TodoTask)) is not TodoTask task) return;
            e.Handled = true;
            drop(task);
        };
    }

    private void MoreTasks_Click(object sender, RoutedEventArgs e)
    {
        if (!CalendarEnabled) { _listVisibleLimit += 12; RefreshTasks(); return; }
        _calendarVisibleLimit += 50; RefreshTasks();
    }
}
