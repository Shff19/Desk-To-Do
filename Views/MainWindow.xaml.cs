using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class MainWindow : Window
{
    private void Calendar_Click(object sender, RoutedEventArgs e) => _runtime.ShowTaskCalendar();
    private void Export_Click(object sender, RoutedEventArgs e) => _runtime.ExportTasks(this);
    private readonly AppRuntime _runtime;
    private string _currentView = "today";
    private bool _refreshingFilters;

    public MainWindow(AppRuntime runtime)
    {
        _runtime = runtime;
        InitializeComponent();
        WorkspaceSearchWindow.Bind(this, runtime);
        InitializeJobWorkbench();
        ThemedWindows.Prepare(this);
        Loaded += (_, _) => DesktopLayout.FitDialog(this);
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshAll(); };
        WorkspaceTabs.SelectionChanged += (_, e) =>
        {
            if (IsVisible && e.OriginalSource == WorkspaceTabs) RefreshSelectedTab();
        };
        _runtime.StateChanged += Runtime_StateChanged;
        _runtime.SaveStatusChanged += Runtime_SaveStatusChanged;
        Runtime_SaveStatusChanged(this, EventArgs.Empty);
    }

    private void Runtime_SaveStatusChanged(object? sender, EventArgs e)
    {
        SaveWarningPanel.Visibility = _runtime.HasUnsavedChanges ? Visibility.Visible : Visibility.Collapsed;
        SaveWarningPanel.ToolTip = _runtime.LastSaveError;
    }

    private void RetrySave_Click(object sender, RoutedEventArgs e) => _runtime.PersistState();

    public void SelectTask(Guid id)
    {
        var task = _runtime.State.Tasks.FirstOrDefault(item => item.Id == id);
        if (task is null)
        {
            return;
        }

        WorkspaceTabs.SelectedIndex = 0;
        _currentView = task.IsDeleted ? "recycle" : task.IsCompleted ? "completed" : "all";
        _refreshingFilters = true;
        try
        {
            SearchBox.Clear();
            CategoryFilter.SelectedItem = null;
            ProjectFilter.SelectedItem = null;
        }
        finally
        {
            _refreshingFilters = false;
        }

        RefreshAll();
        TaskGrid.SelectedItem = task;
        TaskGrid.ScrollIntoView(task);
    }

    private void Runtime_StateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshAll);
            return;
        }

        RefreshAll();
    }

    private void RefreshAll()
    {
        if (!IsVisible) return;
        _runtime.ApplyResourcesIfChanged();
        RefreshSelectedTab();
        RefreshDashboard();
        DataLocationText.Text = _runtime.DataFilePath;
    }

    private void RefreshSelectedTab()
    {
        switch (WorkspaceTabs.SelectedIndex)
        {
            case 0:
                RefreshFilterChoices();
                RefreshTaskList();
                break;
            case 1:
                RefreshNotes();
                RefreshShortcuts();
                break;
            case 2:
                ActivityList.ItemsSource = _runtime.State.TaskActivities.OrderByDescending(item => item.Timestamp).Take(500).ToList();
                break;
            case 3:
                RefreshJobWorkbench();
                break;
        }
    }

    private void RefreshFilterChoices()
    {
        var selectedCategory = CategoryFilter.SelectedItem as string ?? "全部类别";
        var selectedProject = ProjectFilter.SelectedItem as string ?? "全部事项";
        _refreshingFilters = true;
        try
        {
            CategoryFilter.Items.Clear();
            CategoryFilter.Items.Add("全部类别");
            foreach (var category in _runtime.GetCategories())
            {
                CategoryFilter.Items.Add(category);
            }

            CategoryFilter.SelectedItem = CategoryFilter.Items.Contains(selectedCategory) ? selectedCategory : "全部类别";

            ProjectFilter.Items.Clear();
            ProjectFilter.Items.Add("全部事项");
            foreach (var project in _runtime.GetProjects())
            {
                ProjectFilter.Items.Add(project);
            }

            ProjectFilter.SelectedItem = ProjectFilter.Items.Contains(selectedProject) ? selectedProject : "全部事项";
        }
        finally
        {
            _refreshingFilters = false;
        }
    }

    private void RefreshTaskList()
    {
        var selectedId = (TaskGrid.SelectedItem as TodoTask)?.Id;
        var today = DateTime.Today;
        var search = SearchBox.Text.Trim();
        var category = CategoryFilter.SelectedItem as string ?? "全部类别";
        var project = ProjectFilter.SelectedItem as string ?? "全部事项";

        IEnumerable<TodoTask> query = TaskQueryService.Filter(_runtime.State.Tasks, _currentView, today);

        if (!string.Equals(category, "全部类别", StringComparison.Ordinal))
        {
            query = query.Where(task => string.Equals(task.Category, category, StringComparison.CurrentCultureIgnoreCase));
        }

        if (!string.Equals(project, "全部事项", StringComparison.Ordinal))
        {
            query = query.Where(task => string.Equals(task.Project, project, StringComparison.CurrentCultureIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(task => TaskQueryService.MatchesQuery(task, search));
        }

        var tasks = TaskQueryService.Sort(query, _currentView == "myday" ? "plan" : _runtime.State.Settings.TaskSort).ToList();

        TaskGrid.ItemsSource = tasks;
        TaskGrid.SelectedItem = selectedId.HasValue
            ? tasks.FirstOrDefault(task => task.Id == selectedId.Value)
            : null;
        TaskCountText.Text = tasks.Count == 0 ? "当前没有匹配的待办。" : $"显示 {tasks.Count} 项待办 · 双击查看详情 · 勾选即可完成";
        SearchWatermark.Visibility = string.IsNullOrWhiteSpace(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        (ViewTitleText.Text, ViewSubtitleText.Text) = _currentView switch
        {
            "today" => ("今天", "到期、逾期、今日开始或今日提醒的事项"),
            "myday" => ("我的今天", "按手选顺序显示；在详情中安排、移出或调整先后"),
            "inbox" => ("个人待整理", "打开详情安排工作，或标记已整理并保留在全部待办"),
            "upcoming" => ("未来 7 天", "今天起 7 天内到期，含尚未完成的逾期事项"),
            "recycle" => ("回收站", "可以恢复；仅永久删除才移除记录"),
            "completed" => ("已完成", "回顾已经完成的工作"),
            _ => ("全部进行中", "按紧急程度和截止日期排序")
        };
        RefreshViewNavigation();
        RefreshTaskActions();
    }

    private static bool IsTodayTask(TodoTask task, DateTime today)
        // Today's dates retain completed tasks; only unfinished overdue tasks carry forward.
        => TaskQueryService.IsToday(task, today);

    private void RefreshDashboard()
    {
        var today = DateTime.Today;
        var todayTasks = _runtime.State.Tasks
            .Where(task => IsTodayTask(task, today))
            .ToList();
        var completed = todayTasks.Count(task => task.IsCompleted);
        var overdue = _runtime.State.Tasks.Count(task => task.IsOverdue);
        var percentage = todayTasks.Count == 0 ? 0 : (int)Math.Round(completed * 100.0 / todayTasks.Count);

        TodaySummaryText.Text = todayTasks.Count == 0
            ? "今天暂时没有日期任务"
            : $"{todayTasks.Count} 项日期任务 · 已完成 {completed} 项" + (overdue > 0 ? $" · 逾期 {overdue} 项" : string.Empty);
        TodayProgressBar.Value = percentage;
        TodayProgressText.Text = $"{percentage}%";
    }

    private void RefreshNotes()
    {
        var notes = _runtime.State.Notes
            .OrderByDescending(note => note.DesktopVisible)
            .ThenByDescending(note => note.UpdatedAt)
            .ToList();
        NoteList.ItemsSource = notes;
        NoteEmptyText.Visibility = notes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshNoteActions();
    }

    private void RefreshViewNavigation()
    {
        SetViewButtonState(TodayViewButton, _currentView == "today");
        SetViewButtonState(MyDayViewButton, _currentView == "myday");
        SetViewButtonState(InboxViewButton, _currentView == "inbox");
        SetViewButtonState(UpcomingViewButton, _currentView == "upcoming");
        SetViewButtonState(AllViewButton, _currentView == "all");
        SetViewButtonState(CompletedViewButton, _currentView == "completed");
        SetViewButtonState(RecycleViewButton, _currentView == "recycle");
    }

    private void SetViewButtonState(Button button, bool selected)
    {
        button.Background = selected
            ? (Brush)FindResource("AccentSoftBrush")
            : (Brush)FindResource("SurfaceSoftBrush");
        button.Foreground = selected
            ? (Brush)FindResource("TextBrush")
            : (Brush)FindResource("MutedTextBrush");
        button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void RefreshTaskActions()
    {
        var hasSelection = SelectedTask is not null;
        EditTaskButton.IsEnabled = hasSelection && SelectedTask?.IsDeleted != true;
        DetailsTaskButton.IsEnabled = hasSelection;
        RestoreTaskButton.Visibility = SelectedTask?.IsDeleted == true ? Visibility.Visible : Visibility.Collapsed;
        DeleteTaskButton.Content = SelectedTask?.IsDeleted == true ? "永久删除" : "删除";
        DeleteTaskButton.IsEnabled = hasSelection;
    }

    private void RefreshNoteActions()
    {
        var hasSelection = SelectedNote is not null;
        EditNoteButton.IsEnabled = hasSelection;
        DeleteNoteButton.IsEnabled = hasSelection;
    }

    private void RefreshShortcuts()
    {
        ShortcutPanel.Children.Clear();
        foreach (var shortcut in _runtime.State.Shortcuts.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var button = new Button
            {
                Tag = shortcut,
                Width = 75,
                Height = 68,
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(5),
                Background = (System.Windows.Media.Brush)FindResource("AccentSoftBrush"),
                Foreground = (System.Windows.Media.Brush)FindResource("TextBrush"),
                ToolTip = $"{shortcut.Name}\n{shortcut.Target}\n右键可编辑或删除"
            };
            button.Content = new StackPanel
            {
                Children =
                {
                    ShortcutIcons.Create(shortcut.Icon, 24),
                    new TextBlock { Text = shortcut.Name, FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI"), FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 62, HorizontalAlignment = HorizontalAlignment.Center }
                }
            };
            button.Click += ShortcutButton_Click;

            var menu = new ContextMenu();
            var edit = new MenuItem { Header = "编辑" };
            edit.Click += (_, _) => _runtime.EditShortcut(shortcut);
            var delete = new MenuItem { Header = "删除" };
            delete.Click += (_, _) => _runtime.DeleteShortcut(shortcut);
            menu.Items.Add(edit);
            menu.Items.Add(delete);
            button.ContextMenu = menu;
            ShortcutPanel.Children.Add(button);
        }

        if (ShortcutPanel.Children.Count == 0)
        {
            ShortcutPanel.Children.Add(new TextBlock
            {
                Text = "添加网站、文件夹或应用程序，便于一键启动。",
                FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI"),
                FontSize = 11,
                Foreground = (System.Windows.Media.Brush)FindResource("MutedTextBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 8)
            });
        }
    }

    private TodoTask? SelectedTask => TaskGrid.SelectedItem as TodoTask;
    private StickyNote? SelectedNote => NoteList.SelectedItem as StickyNote;

    private void AddTask_Click(object sender, RoutedEventArgs e) => _runtime.CreateTask();
    private void EditTask_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTask is null)
        {
            ThemedMessageBox.Show("请先选择一项待办。", "Desk Todo");
            return;
        }

        _runtime.EditTask(SelectedTask);
    }

    private void DeleteTask_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTask is null)
        {
            ThemedMessageBox.Show("请先选择一项待办。", "Desk Todo");
            return;
        }

        _runtime.DeleteTask(SelectedTask);
    }

    private void TaskGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshTaskActions();
    private void NoteList_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshNoteActions();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z && Keyboard.FocusedElement is not TextBox)
        { _runtime.UndoLastAction(); e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
        {
            _runtime.CreateTask();
            e.Handled = true;
            return;
        }

        var search = JobWorkbenchTab.IsSelected ? _jobSearchBox : WorkspaceTabs.SelectedIndex == 0 ? SearchBox : null;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F && search is not null)
        {
            search.Focus();
            search.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && search is { Text.Length: > 0 })
        {
            search.Clear();
            e.Handled = true;
        }
    }
    private void ToggleWidget_Click(object sender, RoutedEventArgs e) => _runtime.ToggleWidget();
    private void WorkspaceSearch_Click(object sender, RoutedEventArgs e) => _runtime.ShowWorkspaceSearch(this);
    private void Appearance_Click(object sender, RoutedEventArgs e) => _runtime.OpenAppearanceSettings();
    private void Backup_Click(object sender, RoutedEventArgs e) => _runtime.ShowDataTools();
    private void OpenData_Click(object sender, RoutedEventArgs e) => _runtime.OpenDataFolder();
    private void TaskDetails_Click(object sender, RoutedEventArgs e) { if (SelectedTask is { } task) _runtime.ShowTaskDetails(task); }
    private void RestoreTask_Click(object sender, RoutedEventArgs e) { if (SelectedTask is { } task) _runtime.RestoreTask(task); }
    private void Undo_Click(object sender, RoutedEventArgs e) => _runtime.UndoLastAction();
    private void AddNote_Click(object sender, RoutedEventArgs e) => _runtime.CreateNote();
    private void EditNote_Click(object sender, RoutedEventArgs e) => _runtime.EditNote(SelectedNote);
    private void DeleteNote_Click(object sender, RoutedEventArgs e) => _runtime.DeleteNote(SelectedNote);
    private void AddShortcut_Click(object sender, RoutedEventArgs e) => _runtime.CreateShortcut();

    private void ViewButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string view })
        {
            _currentView = view;
            RefreshTaskList();
        }
    }

    private void FilterControl_Changed(object sender, RoutedEventArgs e)
    {
        if (!_refreshingFilters)
        {
            RefreshTaskList();
        }
    }

    private void TaskGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SelectedTask is not null)
        {
            _runtime.ShowTaskDetails(SelectedTask);
        }
    }

    private void TaskCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: TodoTask task, IsChecked: bool isChecked })
        {
            _runtime.ToggleTaskCompleted(task, isChecked);
        }
    }

    private void NoteList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SelectedNote is not null)
        {
            _runtime.EditNote(SelectedNote);
        }
    }

    private void ShortcutButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: QuickShortcut shortcut })
        {
            _runtime.LaunchShortcut(shortcut);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_runtime.IsExiting)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _runtime.StateChanged -= Runtime_StateChanged;
        _runtime.SaveStatusChanged -= Runtime_SaveStatusChanged;
    }
}

