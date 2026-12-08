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
    private bool _refreshing;

    public TaskDetailsWindow(AppRuntime runtime, TodoTask task)
    {
        ThemedWindows.Prepare(this);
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
        Closed += (_, _) => runtime.StateChanged -= RuntimeChanged;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void RuntimeChanged(object? sender, EventArgs e) => Refresh();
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
            if (_task.DeletedAt.HasValue) _body.Children.Add(Text($"移入回收站于 {_task.DeletedAt:yyyy/M/d HH:mm}", 12, true));
            if (!string.IsNullOrWhiteSpace(_task.Notes)) _body.Children.Add(Text(_task.Notes));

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
                var check = new CheckBox { IsChecked = item.Done, IsEnabled = !_task.IsDeleted, VerticalAlignment = VerticalAlignment.Center,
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
}
