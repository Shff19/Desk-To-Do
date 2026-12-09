using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class TaskEditorWindow : Window
{
    private readonly TodoTask _workingCopy;
    private bool _completionRequested;

    public TaskEditorWindow(AppRuntime runtime, TodoTask? task)
    {
        _workingCopy = task?.Clone() ?? new TodoTask
        {
            Status = TodoStatus.NotStarted,
            Priority = TodoPriority.Normal,
            ShowOnWidget = true
        };

        InitializeComponent();
        ThemedWindows.Prepare(this);
        Loaded += (_, _) => DesktopLayout.FitDialog(this);
        EditorTitleText.Text = task is null ? "新建待办" : "编辑待办";

        foreach (var project in runtime.GetProjects())
        {
            ProjectBox.Items.Add(project);
        }

        foreach (var category in runtime.GetCategories())
        {
            CategoryBox.Items.Add(category);
        }

        TitleBox.Text = _workingCopy.Title;
        ProjectBox.Text = _workingCopy.Project;
        CategoryBox.Text = _workingCopy.Category;
        StartDatePicker.SelectedDate = _workingCopy.StartDate;
        DueDatePicker.SelectedDate = _workingCopy.DueDate;
        ReminderDatePicker.SelectedDate = _workingCopy.ReminderAt?.Date;
        ReminderTimeBox.Text = _workingCopy.ReminderAt?.ToString("HH:mm") ?? "09:00";
        SelectComboValue(StatusBox, _workingCopy.Status.ToString());
        SelectComboValue(PriorityBox, _workingCopy.Priority.ToString());
        ProgressSlider.Value = _workingCopy.Progress;
        CurrentStepBox.Text = _workingCopy.StepCurrent.ToString(CultureInfo.InvariantCulture);
        TotalStepBox.Text = _workingCopy.StepTotal.ToString(CultureInfo.InvariantCulture);
        CurrentStepBox.IsEnabled = TotalStepBox.IsEnabled = _workingCopy.Checklist.Count == 0;
        ProgressSlider.IsEnabled = _workingCopy.StepTotal == 0;
        TotalStepBox.TextChanged += (_, _) => ProgressSlider.IsEnabled = int.TryParse(TotalStepBox.Text, out var count) && count == 0;
        ShowOnWidgetCheckBox.IsChecked = _workingCopy.ShowOnWidget;
        NotesBox.Text = _workingCopy.Notes;
        SourceBox.Text = _workingCopy.SourceTarget ?? "";
        StatusBox.SelectionChanged += (_, _) =>
            _completionRequested = GetEnumValue<TodoStatus>(StatusBox, TodoStatus.NotStarted) == TodoStatus.Completed;
        TitleBox.Focus();
    }

    public TodoTask? Result { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string? source = null;
        if (!string.IsNullOrWhiteSpace(SourceBox.Text) && !ShortcutTarget.TryCaptureSource(SourceBox.Text, out source))
        {
            ThemedMessageBox.Show(this, "来源需为本机完整路径或 http/https 网页地址。", "待办详情");
            SourceBox.Focus();
            return;
        }
        foreach (var picker in new[] { StartDatePicker, DueDatePicker, ReminderDatePicker })
        {
            if (!string.IsNullOrWhiteSpace(picker.Text) && !DateTime.TryParse(picker.Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out _))
            { ThemedMessageBox.Show(this, "日期格式无效，请重新选择日期。", "待办详情"); picker.Focus(); return; }
        }
        DateTime? reminderAt = null;
        if (ReminderDatePicker.SelectedDate.HasValue)
        {
            if (!TimeSpan.TryParse(ReminderTimeBox.Text.Trim(), CultureInfo.CurrentCulture, out var time)
                || time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
            {
                ThemedMessageBox.Show("提醒时间格式应为 HH:mm，例如 09:30。", "待办详情", MessageBoxButton.OK, MessageBoxImage.Warning);
                ReminderTimeBox.Focus();
                return;
            }

            reminderAt = ReminderDatePicker.SelectedDate.Value.Date.Add(time);
        }

        if (!_workingCopy.TryApplyEdit(
                TitleBox.Text,
                CurrentStepBox.Text,
                TotalStepBox.Text,
                StartDatePicker.SelectedDate,
                DueDatePicker.SelectedDate,
                GetEnumValue<TodoStatus>(StatusBox, TodoStatus.NotStarted),
                (int)Math.Round(ProgressSlider.Value),
                _completionRequested,
                out var error))
        {
            ThemedMessageBox.Show(error.Message, "待办详情", MessageBoxButton.OK, MessageBoxImage.Warning);
            Control focusTarget = error.PropertyName switch
            {
                nameof(TodoTask.Title) => TitleBox,
                nameof(TodoTask.DueDate) => DueDatePicker,
                _ => TotalStepBox
            };
            focusTarget.Focus();
            return;
        }

        _workingCopy.Project = ProjectBox.Text.Trim();
        _workingCopy.Category = CategoryBox.Text.Trim();
        _workingCopy.ReminderAt = reminderAt;
        _workingCopy.Priority = GetEnumValue<TodoPriority>(PriorityBox, TodoPriority.Normal);
        _workingCopy.ShowOnWidget = ShowOnWidgetCheckBox.IsChecked == true;
        _workingCopy.Notes = NotesBox.Text.Trim();
        _workingCopy.SourceTarget = source;
        _workingCopy.UpdatedAt = DateTime.Now;
        Result = _workingCopy;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ProgressSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ProgressText is not null)
        {
            ProgressText.Text = $"{Math.Round(e.NewValue):0}%";
        }
    }

    private static void SelectComboValue(System.Windows.Controls.ComboBox comboBox, string value)
    {
        foreach (var item in comboBox.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), value, StringComparison.Ordinal))
            {
                comboBox.SelectedItem = item;
                return;
            }
        }
    }

    private static T GetEnumValue<T>(System.Windows.Controls.ComboBox comboBox, T fallback) where T : struct, Enum
    {
        var value = (comboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        return Enum.TryParse<T>(value, out var parsed) ? parsed : fallback;
    }
}
