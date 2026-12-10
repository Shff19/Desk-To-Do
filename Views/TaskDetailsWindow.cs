using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public sealed class TaskDetailsWindow : Window
{
    private readonly AppRuntime _runtime;
    private readonly TodoTask _task;
    private readonly StackPanel _body = new() { Margin = new Thickness(20) };
    private readonly TextBox _newItem = new() { MinHeight = 38, ToolTip = "输入子任务，按 Enter 添加", Margin = new Thickness(0, 4, 0, 8) };
    private TextBlock? _focusStatusText;
    private bool _refreshing;

    public TaskDetailsWindow(AppRuntime runtime, TodoTask task)
    {
        ThemedWindows.Prepare(this);
        WorkspaceSearchWindow.Bind(this, runtime);
        _runtime = runtime; _task = task;
        Title = "待办详情与历史"; Width = 480; Height = 660; MinWidth = 380; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        SetResourceReference(BackgroundProperty, "AppBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        Content = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        System.Windows.Automation.AutomationProperties.SetName(_newItem, "新子任务");
        _newItem.KeyDown += (_, e) => { if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(_newItem.Text)) { var title = _newItem.Text; _newItem.Clear(); runtime.AddChecklistItem(task, title); e.Handled = true; } };
        Loaded += (_, _) => { DesktopLayout.FitDialog(this); Refresh(); };
        runtime.StateChanged += RuntimeChanged;
        runtime.FocusChanged += RuntimeFocusChanged;
        Closed += (_, _) =>
        {
            runtime.StateChanged -= RuntimeChanged;
            runtime.FocusChanged -= RuntimeFocusChanged;
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void RuntimeChanged(object? sender, EventArgs e) => Refresh();
    private void RuntimeFocusChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(UpdateFocusStatusText);
            return;
        }
        UpdateFocusStatusText();
    }

    private void UpdateFocusStatusText()
    {
        if (_focusStatusText is null) return;
        var isFocused = _runtime.FocusedTaskId == _task.Id;
        var liveSeconds = _runtime.GetLiveTrackedSeconds(_task);
        var total = liveSeconds > 0 ? FocusDuration.FormatCompact(liveSeconds) : "尚未记录";
        if (!isFocused)
        {
            _focusStatusText.Text = $"专注耗时：累计 {total}";
            return;
        }
        var state = _runtime.IsFocusRunning ? "计时中" : "已暂停";
        var clock = FocusDuration.FormatClock(_runtime.FocusDisplaySeconds);
        _focusStatusText.Text = $"专注耗时：{state}（{(_runtime.FocusIsCountdown ? clock : "+" + clock)}） · 累计 {total}";
    }
    private static TextBlock Text(string value, double size = 13, bool muted = false)
    {
        var block = new TextBlock { Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        block.SetResourceReference(TextBlock.ForegroundProperty, muted ? "MutedTextBrush" : "TextBrush"); return block;
    }
    private static Button ActionButton(string text, Action action)
    {
        var button = new Button { Content = text, MinHeight = 36, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 6, 12, 6) };
        button.Click += (_, _) => action(); return button;
    }
    private void Refresh()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            _body.Children.Clear();
            _focusStatusText = null;
            _body.Children.Add(Text(_task.Title, 22));
            _body.Children.Add(Text($"{_task.StatusText} · {_task.Progress}% · {_task.PriorityText}优先级", 12, true));
            var actions = new WrapPanel(); _body.Children.Add(actions);
            if (_task.IsDeleted) actions.Children.Add(ActionButton("恢复待办", () => _runtime.RestoreTask(_task)));
            else
            {
                actions.Children.Add(ActionButton(_task.IsCompleted ? "重新打开" : "标记完成", () => _runtime.ToggleTaskCompleted(_task, !_task.IsCompleted)));
                actions.Children.Add(ActionButton("编辑", () => _runtime.EditTask(_task)));
            }
            actions.Children.Add(ActionButton(_task.IsDeleted ? "永久删除" : "移入回收站", () => _runtime.DeleteTask(_task)));
            _body.Children.Add(Text(_task.DateRangeText, 13));
            _body.Children.Add(Text("提醒：" + _task.ReminderText, 12, true));
            if (!string.IsNullOrWhiteSpace(_task.Project + _task.Category)) _body.Children.Add(Text($"项目：{_task.Project}    类别：{_task.Category}", 12, true));
            if (_task.CompletedAt.HasValue) _body.Children.Add(Text($"完成于 {_task.CompletedAt:yyyy/M/d HH:mm}", 12, true));
            if (_task.IsCompleted && _task.TrackedSeconds > 0) _body.Children.Add(Text($"累计专注：{_task.TrackedTimeText}", 12, true));
            if (_task.DeletedAt.HasValue) _body.Children.Add(Text($"移入回收站于 {_task.DeletedAt:yyyy/M/d HH:mm}", 12, true));
            if (!string.IsNullOrWhiteSpace(_task.Notes)) _body.Children.Add(Text(_task.Notes));
            if (ShortcutTarget.TryCaptureSource(_task.SourceTarget, out var source))
            {
                var open = ActionButton("打开来源 ↗", () => _runtime.LaunchShortcut(new QuickShortcut { Name = _task.Title, Target = source }));
                open.ToolTip = source;
                _body.Children.Add(open);
            }

            if (!_task.IsCompleted && !_task.IsDeleted)
            {
                _focusStatusText = Text(string.Empty, 13);
                UpdateFocusStatusText();
                _body.Children.Add(_focusStatusText);
                var focusButtons = new WrapPanel();
                var isFocused = _runtime.FocusedTaskId == _task.Id;
                if (isFocused)
                {
                    focusButtons.Children.Add(ActionButton(_runtime.IsFocusRunning ? "暂停专注" : "继续专注", () => _runtime.ToggleFocusPause()));
                    focusButtons.Children.Add(ActionButton("结束并保存", () => _runtime.StopFocus()));
                }
                else
                {
                    focusButtons.Children.Add(ActionButton("专注 25m", () => _runtime.StartFocus(_task, 25)));
                    focusButtons.Children.Add(ActionButton("正计时", () => _runtime.StartFocus(_task, null)));
                }
                if (_task.TrackedSeconds > 0 || isFocused)
                {
                    focusButtons.Children.Add(ActionButton("清零耗时", () => _runtime.ResetTaskTrackedTime(_task)));
                }
                _body.Children.Add(focusButtons);

                var plan = _task.Plan;
                _body.Children.Add(Text(plan is null ? "工作计划：尚未安排" : $"工作计划：{plan.Date:M/d} · {plan.TimeLabel}", 13));
                var planning = new WrapPanel();
                planning.Children.Add(ActionButton("今天做", () => _runtime.PlanForDay(_task, DateTime.Today)));
                planning.Children.Add(ActionButton("明天做", () => _runtime.PlanForDay(_task, DateTime.Today.AddDays(1))));
                if (plan is not null)
                {
                    planning.Children.Add(ActionButton("上移", () => _runtime.MoveInDayPlan(_task, -1)));
                    planning.Children.Add(ActionButton("下移", () => _runtime.MoveInDayPlan(_task, 1)));
                    planning.Children.Add(ActionButton("移出计划", () => _runtime.ClearDayPlan(_task)));
                }
                if (_task.NeedsTriage) planning.Children.Add(ActionButton("标记已整理", () => _runtime.FinishTriage(_task)));
                _body.Children.Add(planning);
            }

            _body.Children.Add(Text("重复", 15));
            var repeat = new ComboBox { MinHeight = 38, Margin = new Thickness(0, 0, 0, 14), IsEnabled = !_task.IsDeleted };
            foreach (var (rule, label) in RepeatRules.Choices)
                repeat.Items.Add(new ComboBoxItem { Content = label, Tag = rule, IsSelected = rule == _task.Repeat });
            repeat.SelectionChanged += (_, _) => { if (!_refreshing && repeat.SelectedItem is ComboBoxItem { Tag: RepeatRule rule }) _runtime.SetRepeat(_task, rule); };
            _body.Children.Add(repeat);
            if (_task.NextOccurrenceId.HasValue) _body.Children.Add(Text("已生成下一次。重新打开本次不会重复生成。", 11, true));
            _body.Children.Add(Text($"子任务 · {_task.StepCurrent}/{_task.StepTotal}", 15));
            foreach (var item in _task.Checklist)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
                var remove = ActionButton("移除", () => _runtime.RemoveChecklistItem(_task, item)); remove.IsEnabled = !_task.IsDeleted;
                DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
                var check = new CheckBox { Tag = item.Id, IsChecked = item.Done, IsEnabled = !_task.IsDeleted, VerticalAlignment = VerticalAlignment.Center,
                    Content = new TextBlock { Text = item.Title, TextWrapping = TextWrapping.Wrap } };
                check.Click += (_, _) => _runtime.SetChecklistDone(_task, item, check.IsChecked == true);
                row.Children.Add(check); _body.Children.Add(row);
            }
            if (!_task.IsDeleted)
            {
                _body.Children.Add(_newItem);
                _body.Children.Add(ActionButton("＋ 添加子任务", () => { var title = _newItem.Text; _newItem.Clear(); _runtime.AddChecklistItem(_task, title); }));
            }
            _body.Children.Add(Text("历史记录", 15));
            var activities = _runtime.State.TaskActivities.Where(a => a.TaskId == _task.Id).OrderByDescending(a => a.Timestamp).Take(100).ToList();
            if (activities.Count == 0) _body.Children.Add(Text("本次升级后的操作会记录在这里。", 12, true));
            foreach (var item in activities)
            {
                _body.Children.Add(Text(item.Summary, 12));
                if (!string.IsNullOrWhiteSpace(item.Details)) _body.Children.Add(Text(item.Details, 11, true));
            }
        }
        finally { _refreshing = false; }
    }

    internal void RevealStep(Guid id)
    {
        var check = _body.Children.OfType<DockPanel>().SelectMany(row => row.Children.OfType<CheckBox>())
            .FirstOrDefault(box => Equals(box.Tag, id));
        check?.Focus();
        check?.BringIntoView();
    }
}
