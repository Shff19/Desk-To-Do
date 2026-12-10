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
    private Border CreateTaskRow(TodoTask task)
    {
        var isFocused = _runtime.FocusedTaskId == task.Id;
        var isFocusRunning = isFocused && _runtime.IsFocusRunning;
        var urgent = task.Priority == TodoPriority.Urgent || task.IsOverdue;
        var high = task.Priority == TodoPriority.High || task.IsDueToday;
        var blocked = task.Status == TodoStatus.Blocked;
        var accent = blocked
            ? Color.FromRgb(133, 82, 30)
            : urgent ? Color.FromRgb(177, 49, 65) : high ? Color.FromRgb(126, 88, 24) : Color.FromRgb(29, 105, 112);
        var settings = _runtime.State.Settings;
        var typography = (FontSize: TypographySettings.Size(settings.TaskFontSize), FontWeight: settings.TaskBold ? FontWeights.Bold : FontWeights.Normal);
        var titleSize = typography.FontSize;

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
        if (task.IsCompleted)
        {
            row.Opacity = 0.72;
        }
        row.SetResourceReference(Border.BackgroundProperty, "WidgetTaskBrush");
        row.SetResourceReference(Border.BorderBrushProperty, "WidgetBorderBrush");
        var dueHighlight = settings.Reminders.Highlight && ReminderSchedule.IsDue(task, settings.Reminders, DateTime.Now);
        var reminderColor = WidgetThemeCatalog.TryNormalizeTextColor(settings.Reminders.HighlightColor, out _, out var customHighlight) ? customHighlight : Color.FromRgb(165, 31, 61);
        if (dueHighlight)
        {
            var wash = WidgetThemeCatalog.GetTheme(_runtime.State.Settings.WidgetTheme).Dark
                ? Color.FromRgb(68, 32, 40)
                : Color.FromRgb(255, 232, 236);
            row.Background = new SolidColorBrush(wash);
            row.BorderBrush = new SolidColorBrush(reminderColor);
            row.BorderThickness = new Thickness(3, 1, 1, 1);
        }
        else if (isFocused)
        {
            row.BorderBrush = new SolidColorBrush(isFocusRunning ? Color.FromRgb(42, 157, 143) : Color.FromRgb(186, 134, 42));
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
            ToolTip = task.NextStep is { } step ? $"完成下一步：{step.Title}" : task.IsCompleted ? "重新打开事项" : "标记为完成（可撤销）",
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
        grid.Children.Add(complete);

        var body = new StackPanel();
        Grid.SetColumn(body, 1);
        var title = new TextBlock
        {
            Text = task.NextStep?.Title ?? task.Title,
            FontFamily = TypographySettings.Family(settings.TaskFontFamily),
            FontSize = titleSize,
            FontWeight = typography.FontWeight,
            TextWrapping = TextWrapping.Wrap,
            FontStyle = settings.TaskItalic ? FontStyles.Italic : FontStyles.Normal
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TaskTextBrush");
        if (dueHighlight) { title.Foreground = new SolidColorBrush(reminderColor); title.FontWeight = FontWeights.Bold; }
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
            Text = $"{(task.NextStep is null ? "" : task.Title + "  ·  ")}{TaskContext(task)}  ·  {DueText(task)}{trackedSuffix}{(task.IsCompleted ? "  ·  已完成" : blocked ? "  ·  受阻" : string.Empty)}",
            FontFamily = TypographySettings.Family(settings.TaskFontFamily),
            FontSize = Math.Max(11, titleSize - 2),
            FontStyle = settings.TaskItalic ? FontStyles.Italic : FontStyles.Normal,
            FontWeight = typography.FontWeight,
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
        _taskListRenderSignature = string.Empty;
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
