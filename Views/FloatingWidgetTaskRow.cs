using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    // Controls capture their task in click handlers. Key by object, not ID: a restored
    // workspace may contain the same IDs but must never reuse the old handlers.
    private readonly record struct RowStyle(DateTime Day, string Family, double Size, bool Bold, bool Italic, bool Dark);
    private readonly record struct RowState(RowStyle Style, string Title, string Project, string Category,
        DateTime? Due, TodoStatus Status, TodoPriority Priority, int Progress, int Current, int Total,
        string? NextStep, int Tracked, bool Planned, bool NeedsTriage, bool Highlighted, bool Focused, bool Running);
    private Dictionary<TodoTask, (RowState State, Border Row)> _taskRows = [];
    private TextBlock? _completedHeader;

    private void RenderTaskRows(IReadOnlyList<TodoTask> visible, IReadOnlyList<TodoTask> completed, TodoTask? editing)
    {
        var settings = _runtime.State.Settings;
        var now = DateTime.Now;
        var style = new RowStyle(now.Date, settings.TaskFontFamily, settings.TaskFontSize, settings.TaskBold,
            settings.TaskItalic, WidgetThemeCatalog.GetTheme(settings.WidgetTheme).Dark);
        var rows = new Dictionary<TodoTask, (RowState, Border)>(visible.Count + completed.Count);
        var desired = new List<UIElement>(visible.Count + completed.Count + 1);
        void AddRow(TodoTask task)
        {
            var focused = _runtime.FocusedTaskId == task.Id;
            var state = new RowState(style, task.Title, task.Project, task.Category, task.DueDate, task.Status,
                task.Priority, task.Progress, task.StepCurrent, task.StepTotal, task.NextStep?.Title, task.TrackedSeconds,
                task.Plan is not null, task.NeedsTriage, settings.Reminders.Highlight && ReminderSchedule.IsDue(task, settings.Reminders, now),
                focused, focused && _runtime.IsFocusRunning);
            var row = _taskRows.TryGetValue(task, out var previous) && previous.State == state
                ? previous.Row : CreateTaskRow(task, state);
            rows.Add(task, (state, row));
            desired.Add(row);
        }
        foreach (var task in visible)
        {
            if (task == editing) desired.Add(_inlineTaskEditor!);
            else AddRow(task);
        }
        if (completed.Count > 0)
        {
            if (_completedHeader is null)
            {
                _completedHeader = new TextBlock { FontSize = 12, Margin = new Thickness(2, 10, 0, 2) };
                _completedHeader.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            }
            _completedHeader.Text = $"今日已完成 · {completed.Count}";
            desired.Add(_completedHeader);
            foreach (var task in completed)
                if (task != editing) AddRow(task);
        }

        // Leave correctly positioned controls attached. Even when the list shrinks, keep
        // the pinned editor attached to preserve keyboard focus, input composition and undo.
        var children = TaskPanel.Children;
        var editorMoved = _inlineTaskEditor is not null && children.IndexOf(_inlineTaskEditor) != desired.IndexOf(_inlineTaskEditor);
        for (var i = children.Count - 1; i >= 0; i--)
            if (children[i] != _inlineTaskEditor && (editorMoved || i >= desired.Count || children[i] != desired[i]))
                children.RemoveAt(i);
        for (var i = 0; i < desired.Count; i++)
            if (i >= children.Count || children[i] != desired[i]) children.Insert(i, desired[i]);
        _taskRows = rows;
    }

    private Border CreateTaskRow(TodoTask task, RowState state)
    {
        var isFocused = state.Focused;
        var isFocusRunning = state.Running;
        var urgent = task.Priority == TodoPriority.Urgent || task.IsOverdue;
        var high = task.Priority == TodoPriority.High || task.IsDueToday;
        var blocked = task.Status == TodoStatus.Blocked;
        var accent = (blocked, urgent, high, state.Style.Dark) switch
        {
            (true, _, _, true) => Color.FromRgb(248, 187, 126),
            (true, _, _, false) => Color.FromRgb(133, 82, 30),
            (_, true, _, true) => Color.FromRgb(255, 161, 175),
            (_, true, _, false) => Color.FromRgb(177, 49, 65),
            (_, _, true, true) => Color.FromRgb(248, 201, 114),
            (_, _, true, false) => Color.FromRgb(126, 88, 24),
            (_, _, _, true) => Color.FromRgb(114, 210, 208),
            _ => Color.FromRgb(29, 105, 112)
        };
        var family = TypographySettings.Family(state.Style.Family);
        var weight = state.Style.Bold ? FontWeights.Bold : FontWeights.Normal;
        var titleSize = TypographySettings.Size(state.Style.Size);

        var row = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(7, 8, 7, 8),
            Margin = new Thickness(0, 3, 0, 3),
            Cursor = Cursors.Hand,
            ToolTip = "点击编辑；右键或拖到日视图时段可安排工作；拖到周/月日期格会修改截止日；↗ 查看详情",
            Tag = task
        };
        row.SetResourceReference(Border.BackgroundProperty, state.Highlighted ? "WidgetDueSurfaceBrush" : "WidgetTaskBrush");
        row.SetResourceReference(Border.BorderBrushProperty, state.Highlighted ? "WidgetDueBorderBrush" : "WidgetBorderBrush");
        if (state.Highlighted)
        {
            row.BorderThickness = new Thickness(3, 1, 1, 1);
        }
        else if (isFocused)
        {
            row.BorderBrush = isFocusRunning ? FocusRunningBrush : FocusPausedBrush;
            row.BorderThickness = new Thickness(3, 1, 1, 1);
        }

        Point? dragOrigin = null;
        var dragged = false;
        row.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is Button) return;
            dragOrigin = e.GetPosition(row);
            dragged = false;
        };
        row.PreviewMouseMove += (_, e) =>
        {
            if (dragOrigin is null || e.LeftButton != MouseButtonState.Pressed || dragged || e.OriginalSource is Button) return;
            var position = e.GetPosition(row);
            if (Math.Abs(position.X - dragOrigin.Value.X) < 8 && Math.Abs(position.Y - dragOrigin.Value.Y) < 8) return;
            dragged = true;
            dragOrigin = null;
            DragDrop.DoDragDrop(row, new DataObject(typeof(TodoTask), task), DragDropEffects.Move);
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (dragged)
            {
                dragged = false;
                e.Handled = true;
                return;
            }
            if (e.OriginalSource is not Button)
            {
                BeginInlineEdit(task);
                e.Handled = true;
            }
        };

        var menu = new ContextMenu();
        AddFocusMenuActions(menu, task, isFocused, isFocusRunning);
        AddPlanningActions(menu, task);
        var edit = new MenuItem { Header = "编辑详情" };
        edit.Click += (_, _) => _runtime.EditTask(task);
        var hide = new MenuItem { Header = "从悬浮窗隐藏" };
        hide.Click += (_, _) => _runtime.HideTaskFromWidget(task);
        var delete = new MenuItem { Header = "删除" };
        delete.Click += (_, _) => _runtime.DeleteTask(task);
        menu.Items.Add(edit);
        menu.Items.Add(hide);
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        row.ContextMenu = menu;

        var showFocusButton = !task.IsCompleted && !task.IsDeleted;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(showFocusButton ? 90 : 62) });
        var complete = new Button
        {
            Content = task.IsCompleted ? "✓" : "○",
            MinHeight = 32,
            ToolTip = state.NextStep is { } step ? $"完成下一步：{step}" : task.IsCompleted ? "重新打开事项" : "标记为完成（可撤销）",
            FontSize = Math.Max(14, titleSize),
            Foreground = TextOpacityBrush(accent),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Top
        };
        complete.Click += (_, e) =>
        {
            e.Handled = true;
            if (task.NextStep is { } next) _runtime.SetChecklistDone(task, next, true);
            else _runtime.ToggleTaskCompleted(task, !task.IsCompleted);
        };
        System.Windows.Automation.AutomationProperties.SetName(complete, $"{complete.ToolTip} · {task.Title}");
        grid.Children.Add(complete);

        var body = new StackPanel();
        Grid.SetColumn(body, 1);
        var title = new TextBlock
        {
            Text = state.NextStep ?? task.Title,
            FontFamily = family,
            FontSize = titleSize,
            FontWeight = state.Highlighted ? FontWeights.Bold : weight,
            TextWrapping = TextWrapping.Wrap,
            FontStyle = state.Style.Italic ? FontStyles.Italic : FontStyles.Normal
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, state.Highlighted ? "WidgetDueTextBrush" : "TaskTextBrush");
        if (task.IsCompleted) title.TextDecorations = TextDecorations.Strikethrough;
        body.Children.Add(title);

        var trackedSuffix = isFocused
            ? (isFocusRunning ? "  ·  ● 专注中" : "  ·  ⏸ 已暂停")
            : string.Empty;
        if (task.TrackedSeconds > 0)
        {
            trackedSuffix += $"  ·  ⏱ {task.TrackedTimeText}";
        }
        var context = new TextBlock
        {
            Text = $"{(state.NextStep is null ? "" : task.Title + "  ·  ")}{TaskContext(task)}  ·  {DueText(task)}{trackedSuffix}{(task.IsCompleted ? "  ·  已完成" : blocked ? "  ·  受阻" : string.Empty)}",
            FontFamily = family,
            FontSize = Math.Max(11, titleSize - 2),
            FontStyle = state.Style.Italic ? FontStyles.Italic : FontStyles.Normal,
            FontWeight = weight,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        };
        context.SetResourceReference(TextBlock.ForegroundProperty, "TaskMutedTextBrush");
        body.Children.Add(context);

        if (task.HasSteps || task.Progress > 0 || task.Status == TodoStatus.InProgress)
        {
            var progressGrid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            progressGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            progressGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            progressGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var progress = new ProgressBar
            {
                Style = (Style)FindResource("ThinProgress"),
                Value = task.Progress,
                Maximum = 100,
                Foreground = new SolidColorBrush(accent),
                VerticalAlignment = VerticalAlignment.Center
            };
            progressGrid.Children.Add(progress);
            var percent = new TextBlock
            {
                Text = $"{task.Progress}%",
                Foreground = TextOpacityBrush(accent),
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(percent, 1);
            progressGrid.Children.Add(percent);

            if (task.HasSteps)
            {
                var steps = new StackPanel { Orientation = Orientation.Horizontal };
                var previous = StepButton("‹", () => _runtime.AdjustTaskStep(task, -1));
                var label = new TextBlock
                {
                    Text = task.StepText,
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(3, 0, 3, 0),
                    Cursor = Cursors.ScrollNS
                };
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                label.MouseWheel += (_, e) =>
                {
                    _runtime.AdjustTaskStep(task, e.Delta > 0 ? 1 : -1);
                    e.Handled = true;
                };
                var next = StepButton("›", () => _runtime.AdjustTaskStep(task, 1));
                steps.Children.Add(previous);
                steps.Children.Add(label);
                steps.Children.Add(next);
                Grid.SetColumn(steps, 2);
                progressGrid.Children.Add(steps);
            }
            body.Children.Add(progressGrid);
        }

        grid.Children.Add(body);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(2, -3, 0, 0)
        };
        if (showFocusButton)
        {
            var focus = TaskActionButton(
                isFocusRunning ? "⏸" : "▶",
                isFocusRunning ? "暂停专注" : isFocused ? "继续专注" : "开始 25 分钟专注");
            focus.FontSize = 11;
            if (isFocused)
            {
                focus.Foreground = TextOpacityBrush(isFocusRunning ? Color.FromRgb(42, 157, 143) : Color.FromRgb(186, 134, 42));
            }
            focus.Click += (_, e) =>
            {
                e.Handled = true;
                if (isFocused) _runtime.ToggleFocusPause();
                else _runtime.StartFocus(task, 25);
            };
            actions.Children.Add(focus);
        }
        var inlineEdit = TaskActionButton("✎", "直接编辑事项");
        inlineEdit.Click += (_, e) =>
        {
            e.Handled = true;
            BeginInlineEdit(task);
        };
        var details = TaskActionButton("↗", "打开完整详情");
        details.Click += (_, e) =>
        {
            e.Handled = true;
            _runtime.OpenTaskInManagement(task);
        };
        actions.Children.Add(inlineEdit);
        actions.Children.Add(details);
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        var bevel = new Border { BorderThickness = new Thickness(0, 1, 0, 0), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, -6, 0, 0), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top };
        bevel.SetResourceReference(Border.BorderBrushProperty, "WidgetSheenBrush");
        Grid.SetColumnSpan(bevel, 3);
        grid.Children.Insert(0, bevel);
        row.Child = grid;
        return row;
    }

    private void AddFocusMenuActions(ContextMenu menu, TodoTask task, bool isFocused, bool isFocusRunning)
    {
        if (task.IsCompleted || task.IsDeleted) return;
        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (isFocused)
        {
            Add(isFocusRunning ? "暂停专注" : "继续专注", () => _runtime.ToggleFocusPause());
            Add("结束并保存专注", () => _runtime.StopFocus());
        }
        else
        {
            Add("开始专注（25 分钟）", () => _runtime.StartFocus(task, 25));
            Add("正计时记录耗时", () => _runtime.StartFocus(task, null));
        }
        menu.Items.Add(new Separator());
    }

    private void BeginInlineEdit(TodoTask task)
    {
        if (_editingTaskId == task.Id) return;
        _editingTaskId = task.Id;
        _inlineTaskEditor = null;
        Refresh();
    }

    private Button TaskActionButton(string content, string toolTip)
    {
        var button = new Button
        {
            Content = content,
            Width = 28,
            Height = 32,
            Padding = new Thickness(0),
            Margin = new Thickness(1, 0, 0, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 13,
            ToolTip = toolTip,
            Cursor = Cursors.Hand
        };
        button.SetResourceReference(Control.ForegroundProperty, "MutedTextBrush");
        System.Windows.Automation.AutomationProperties.SetName(button, toolTip);
        return button;
    }

    private static string TaskContext(TodoTask task)
    {
        var labels = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(task.Project))
        {
            labels.Add(task.Project.Trim());
        }
        if (!string.IsNullOrWhiteSpace(task.Category)
            && !labels.Contains(task.Category.Trim(), StringComparer.CurrentCultureIgnoreCase))
        {
            labels.Add(task.Category.Trim());
        }
        return labels.Count == 0 ? "收件箱" : string.Join(" / ", labels);
    }

    private Button StepButton(string text, Action action)
    {
        var button = new Button
        {
            Content = text,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 0, 4, 0),
            Cursor = Cursors.Hand
        };
        button.SetResourceReference(Control.ForegroundProperty, "MutedTextBrush");
        button.Click += (_, e) =>
        {
            e.Handled = true;
            action();
        };
        return button;
    }

    private static string DueText(TodoTask task)
    {
        if (!task.DueDate.HasValue) return "无截止";
        var days = (task.DueDate.Value.Date - DateTime.Today).Days;
        return days switch
        {
            < 0 => $"逾期 {Math.Abs(days)} 天",
            0 => "今天截止",
            1 => "明天截止",
            < 7 => $"{days} 天后",
            _ => task.DueDate.Value.ToString("M月d日")
        };
    }
}
