using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ComboBox = System.Windows.Controls.ComboBox;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow : Window
{
    private readonly AppRuntime _runtime;
    private readonly DispatcherTimer _positionSaveTimer;
    private readonly Dictionary<Color, SolidColorBrush> _textOpacityBrushes = [];
    private bool _isInitializing;
    private bool _quickOpen;
    private bool _settingsOpen;
    private bool _shortcutsOpen;
    private Guid? _editingTaskId;
    private Border? _inlineTaskEditor;
    private int? _quickDueDays;
    private bool _quickCustomDue;
    private DateTime? _quickDueDate;
    private bool _updatingQuickDue;
    private bool _quickDateInvalid;
    private string _widgetSearch = string.Empty;
    private int _listVisibleLimit = 12;
    private string _lastVisualAppearanceKey = string.Empty;
    private string _taskListRenderSignature = string.Empty;

    public FloatingWidgetWindow(AppRuntime runtime)
    {
        _runtime = runtime;
        _isInitializing = true;
        _positionSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _positionSaveTimer.Tick += (_, _) =>
        {
            _positionSaveTimer.Stop();
            _runtime.PersistWidgetPosition(Left, Top, background: true);
        };

        InitializeComponent();
        WorkspaceSearchWindow.Bind(this, runtime);
        ConfigureSettingChoices();
        InitializeUsability();
        BorderResize.Attach(this, () =>
        {
            _runtime.State.Settings.WidgetWidth = Width;
            _runtime.State.Settings.WidgetHeight = Height;
            _runtime.PersistWidgetPosition(Left, Top);
        });
        BackgroundOpacitySlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OpacitySlider_DragCompleted));
        ContentOpacitySlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OpacitySlider_DragCompleted));
        TextOpacitySlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OpacitySlider_DragCompleted));
        _runtime.StateChanged += Runtime_StateChanged;
        _runtime.SaveStatusChanged += Runtime_SaveStatusChanged;
        _runtime.FocusChanged += Runtime_FocusChanged;
        Runtime_SaveStatusChanged(this, EventArgs.Empty);
        RefreshFocusBar();
        _isInitializing = false;
    }

    private void Runtime_SaveStatusChanged(object? sender, EventArgs e)
    {
        SaveWarningPanel.Visibility = _runtime.HasUnsavedChanges ? Visibility.Visible : Visibility.Collapsed;
        SaveWarningPanel.ToolTip = _runtime.LastSaveError;
    }

    private void RetrySave_Click(object sender, RoutedEventArgs e) => _runtime.PersistState();

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _isInitializing = true;
        try
        {
            Left = _runtime.State.Settings.WidgetLeft;
            Top = _runtime.State.Settings.WidgetTop;
            Width = _runtime.State.Settings.WidgetWidth;
            if (_runtime.State.Settings.WidgetHeight > 0)
            {
                SizeToContent = SizeToContent.Manual;
                Height = _runtime.State.Settings.WidgetHeight;
            }
            Refresh();
            RepositionToVisibleDesktop();
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private void Runtime_StateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(Refresh);
            return;
        }
        Refresh();
    }

    public void EnableVisualTestMode()
    {
        WindowStyle = WindowStyle.SingleBorderWindow;
        AllowsTransparency = false;
        ShowInTaskbar = true;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        Topmost = false;
        Title = "Desk Todo · 视觉测试";
        MinWidth = 420;
        Background = (Brush)Application.Current.Resources["AppBackgroundBrush"];
    }

    private void Refresh()
    {
        _isInitializing = true;
        try
        {
            UpdateSettingsLayout();
            ApplyVisualSettings();
            RefreshSettingControls();
            RefreshShortcuts();
            RefreshCalendar();
            RefreshTasks();
            RefreshUsability();
            RefreshFocusBar();
            RefreshJobSurface();
            LockButton.Content = _runtime.State.Settings.WidgetLocked ? "锁定位置：已开启" : "锁定位置：未开启";
            QuickPanel.Visibility = _quickOpen ? Visibility.Visible : Visibility.Collapsed;
            SettingsPanel.Visibility = _settingsOpen ? Visibility.Visible : Visibility.Collapsed;
            ShortcutsPanel.Visibility = _shortcutsOpen ? Visibility.Visible : Visibility.Collapsed;
            DragGrip.Cursor = _runtime.State.Settings.WidgetLocked ? Cursors.Arrow : Cursors.Hand;
            DragGrip.ToolTip = _runtime.State.Settings.WidgetLocked
                ? "窗口已固定；在设置中切换为可移动后可拖动"
                : "按住抓手拖动窗口；方向键微调位置";
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private void ConfigureSettingChoices()
    {
        foreach (var choice in WidgetThemeCatalog.ThemeChoices)
        {
            ThemeBox.Items.Add(new ComboBoxItem
            {
                Content = CreateThemeChoiceContent(choice),
                Tag = choice.Key,
                ToolTip = $"切换为{choice.Label}主题"
            });
        }

        AddChoice(ViewBox, "我的今天", "myday");
        AddChoice(ViewBox, "个人待整理", "inbox");
        AddChoice(ViewBox, "今日（日期事项）", "today");
        AddChoice(ViewBox, "逾期", "overdue");
        AddChoice(ViewBox, "7 天", "week");
        AddChoice(ViewBox, "无日期", "undated");
        AddChoice(ViewBox, "全部", "all");
        AddChoice(SortBox, "智能排序", "smart");
        AddChoice(SortBox, "优先级", "priority");
        AddChoice(SortBox, "截止日期", "due");
        AddChoice(SortBox, "完成进度", "progress");
        AddChoice(SortBox, "最近更新", "updated");
        AddChoice(SortBox, "事项名称", "title");
        AddChoice(WorkspaceModeBox, "自动（含作业进件槽）", "auto");
        AddChoice(WorkspaceModeBox, "仅个人待办（极简）", "personal");
        AddChoice(WorkspaceModeBox, "作业台优先", "jobs");
        foreach (var preset in QuickCaptureHotkey.Presets)
        {
            AddChoice(QuickHotkeyBox, preset.Label, preset.Key);
        }
    }

    private static void AddChoice(ComboBox box, string label, string value)
        => box.Items.Add(new ComboBoxItem { Content = label, Tag = value });

    private void RefreshSettingControls()
    {
        var settings = _runtime.State.Settings;
        BackgroundOpacitySlider.Value = settings.BackgroundOpacityPercent;
        ContentOpacitySlider.Value = settings.ContentOpacityPercent;
        TextOpacitySlider.Value = settings.TextOpacityPercent;
        BackgroundOpacityText.Text = $"{settings.BackgroundOpacityPercent}%";
        ContentOpacityText.Text = $"{settings.ContentOpacityPercent}%";
        TextOpacityText.Text = $"{settings.TextOpacityPercent}%";
        SelectChoice(ThemeBox, settings.WidgetTheme);
        SelectChoice(ViewBox, settings.WidgetView);
        SelectChoice(SortBox, settings.TaskSort);
        SortBox.IsEnabled = settings.WidgetView != "myday";
        SelectChoice(WorkspaceModeBox, settings.WorkspaceMode);
        SelectChoice(QuickHotkeyBox, settings.QuickCaptureHotkey);
        RefreshProjectChoices();
        AlwaysOnTopButton.Content = settings.WidgetAlwaysOnTop ? "窗口置顶：已开启" : "窗口置顶：未开启";
        StartWithWindowsButton.Content = settings.StartWithWindows ? "开机启动：已开启" : "开机启动：未开启";
        SummaryVisibilityButton.Content = settings.WidgetSummaryVisible ? "隐藏列表概览" : "显示列表概览";
        WidgetSummaryCard.Visibility = settings.WidgetSummaryVisible ? Visibility.Visible : Visibility.Collapsed;
        UpdateQuickDueChips();
        if (_quickOpen) RefreshQuickPreview();
    }

    private void RefreshProjectChoices()
    {
        var selected = _runtime.State.Settings.WidgetProjectFilter;
        ProjectBox.Items.Clear();
        ProjectBox.Items.Add(new ComboBoxItem { Content = "全部项目", Tag = string.Empty });
        foreach (var project in _runtime.GetProjects())
        {
            ProjectBox.Items.Add(new ComboBoxItem { Content = project, Tag = project });
        }

        SelectChoice(ProjectBox, selected);
        if (ProjectBox.SelectedIndex < 0)
        {
            _runtime.State.Settings.WidgetProjectFilter = string.Empty;
            ProjectBox.SelectedIndex = 0;
        }
    }

    private static void SelectChoice(ComboBox box, string value)
    {
        var item = box.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(choice => string.Equals(choice.Tag?.ToString(), value, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
        {
            box.SelectedItem = item;
        }
    }

    private (QuickShortcut Item, string Name, string Target, string Icon, bool Favorite)[]? _shortcutSnapshot;
    private Guid[] _favoriteSnapshot = [];
    private int _shortcutRefreshVersion;

    private void RefreshShortcuts()
    {
        var favorites = GetFavoriteShortcuts();
        var favoriteIds = favorites.Select(shortcut => shortcut.Id).ToArray();
        var favoriteSet = favoriteIds.ToHashSet();
        var ordered = _runtime.State.Shortcuts.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var snapshot = ordered.Select(item => (item, item.Name, item.Target, item.Icon, favoriteSet.Contains(item.Id))).ToArray();
        if (_shortcutSnapshot is not null && _shortcutSnapshot.SequenceEqual(snapshot) && _favoriteSnapshot.SequenceEqual(favoriteIds)) return;
        _shortcutSnapshot = snapshot; _favoriteSnapshot = favoriteIds;
        var offset = FavoriteShortcutScroll.HorizontalOffset;
        var refreshVersion = ++_shortcutRefreshVersion;
        FavoriteShortcutPanel.Children.Clear();
        BackupShortcutPanel.Children.Clear();
        foreach (var shortcut in favorites)
        {
            FavoriteShortcutPanel.Children.Add(CreateShortcutButton(shortcut, favorite: true));
        }

        foreach (var shortcut in ordered)
        {
            BackupShortcutPanel.Children.Add(CreateShortcutButton(shortcut, favorite: favorites.Contains(shortcut), expanded: true));
        }

        if (_runtime.State.Shortcuts.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = "尚未添加快捷链接",
                FontSize = 11,
                Margin = new Thickness(3, 4, 0, 4)
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            BackupShortcutPanel.Children.Add(empty);
        }
        Dispatcher.BeginInvoke(() =>
        {
            if (refreshVersion != _shortcutRefreshVersion) return;
            FavoriteShortcutScroll.ScrollToHorizontalOffset(Math.Min(offset, FavoriteShortcutScroll.ScrollableWidth));
            UpdateShortcutNavigation();
        }, DispatcherPriority.Loaded);
    }

    private List<QuickShortcut> GetFavoriteShortcuts()
    {
        var settings = _runtime.State.Settings;
        if (settings.FavoriteShortcutIds.Count > 0 || settings.ShortcutsInitialized)
        {
            return settings.FavoriteShortcutIds
                .Select(id => _runtime.State.Shortcuts.FirstOrDefault(item => item.Id == id))
                .Where(item => item is not null)
                .Cast<QuickShortcut>()
                .ToList();
        }

        return _runtime.State.Shortcuts
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private FrameworkElement CreateShortcutButton(QuickShortcut shortcut, bool favorite, bool expanded = false)
    {
        var button = new Button
        {
            Tag = shortcut,
            ToolTip = $"{shortcut.Name}\n{shortcut.Target}",
            Style = (Style)FindResource(expanded ? "PanelButton" : "DockButton"),
            Margin = expanded ? new Thickness(0, 0, 6, 6) : new Thickness(2, 0, 2, 0)
        };
        button.Width = expanded ? 88 : 34;
        button.Height = expanded ? 58 : 32;
        button.Margin = new Thickness(0);
        button.Padding = new Thickness(0);
        button.Style = (Style)FindResource("ShortcutTileButton");
        button.Content = expanded
            ? new StackPanel
            {
                Width = 80,
                Children =
                {
                    new Viewbox { Width = 22, Height = 22, Child = ShortcutIcons.Create(shortcut.Icon, 20) },
                    new TextBlock { Text = shortcut.Name, FontSize = 10, Margin = new Thickness(0,4,0,0), TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Width = 76, Foreground = Brushes.WhiteSmoke }
                }
            }
            : new Viewbox { Width = 20, Height = 20, Child = ShortcutIcons.Create(shortcut.Icon, 20) };
        button.Click += (_, e) =>
        {
            e.Handled = true;
            _runtime.LaunchShortcut(shortcut);
        };

        var menu = new ContextMenu();
        var favoriteItem = new MenuItem { Header = favorite ? "移出常用" : "设为常用" };
        favoriteItem.Click += (_, _) =>
        {
            if (favorite) _runtime.UnpinShortcut(shortcut); else _runtime.PinShortcut(shortcut);
        };
        var edit = new MenuItem { Header = "编辑" };
        edit.Click += (_, _) => _runtime.EditShortcut(shortcut);
        var delete = new MenuItem { Header = "删除" };
        delete.Click += (_, _) => _runtime.DeleteShortcut(shortcut);
        menu.Items.Add(favoriteItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(edit);
        menu.Items.Add(delete);
        if (favorite) {
            var earlier=new MenuItem { Header="向前移动" };earlier.Click+=(_,_)=>_runtime.MoveFavorite(shortcut,-1);menu.Items.Add(earlier);
            var later=new MenuItem { Header="向后移动" };later.Click+=(_,_)=>_runtime.MoveFavorite(shortcut,1);menu.Items.Add(later);
        }
        button.ContextMenu = menu;
        if (expanded) {
            var content=new StackPanel { Width=88, Margin=new Thickness(0,0,8,8) };
            var more=new Button { Content=favorite ? "★ 管理" : "⋯ 管理", Height=26, Width=88, Padding=new Thickness(2), Margin=new Thickness(0,4,0,0), FontSize=11, Style=(Style)FindResource("PanelButton") };
            more.Click+=(_,e)=>{e.Handled=true;menu.PlacementTarget=more;menu.IsOpen=true;};
            content.Children.Add(button);content.Children.Add(more);return content;
        }
        button.Margin = new Thickness(2,0,2,0);
        return button;
    }

    private void RefreshTasks()
    {
        var candidates = (CalendarEnabled ? CalendarTasks().Where(task => TaskQueryService.MatchesQuery(task, _widgetSearch)) : FilterTasks()).ToList();
        RefreshWidgetSummary(candidates);
        var limit = CalendarEnabled ? _calendarVisibleLimit : _listVisibleLimit;
        var ordered = CalendarEnabled ? candidates.OrderBy(task => TaskExport.DateOf(task) ?? DateTime.MaxValue).ThenBy(task => task.IsCompleted).ThenBy(task => task.Title) : SortTasks(candidates);
        var visible = ordered.Take(limit).ToList();
        var editingTask = _runtime.State.Tasks.FirstOrDefault(task => task.Id == _editingTaskId && !task.IsDeleted);
        if (editingTask is null)
        {
            _editingTaskId = null;
            _inlineTaskEditor = null;
        }
        else
        {
            // Keep the draft visible even when sorting, filters or midnight move its task out of view.
            var editorIndex = _inlineTaskEditor is null
                ? visible.IndexOf(editingTask)
                : TaskPanel.Children.IndexOf(_inlineTaskEditor);
            visible.Remove(editingTask);
            if (visible.Count == limit)
            {
                visible.RemoveAt(limit - 1);
            }
            visible.Insert(Math.Clamp(editorIndex, 0, visible.Count), editingTask);
            _inlineTaskEditor ??= CreateInlineTaskEditor(editingTask);
        }

        var completedToday = CompletedToday();
        var signature = BuildTaskListSignature(visible, completedToday, editingTask is not null && _inlineTaskEditor is not null);
        if (!string.Equals(_taskListRenderSignature, signature, StringComparison.Ordinal))
        {
            _taskListRenderSignature = signature;
            // Do not detach the editor: its controls also hold selection, undo and unfinished date input.
            for (var index = TaskPanel.Children.Count - 1; index >= 0; index--)
            {
                if (!ReferenceEquals(TaskPanel.Children[index], _inlineTaskEditor))
                {
                    TaskPanel.Children.RemoveAt(index);
                }
            }
            for (var index = 0; index < visible.Count; index++)
            {
                var task = visible[index];
                if (task.Id != _editingTaskId)
                {
                    TaskPanel.Children.Insert(index, CreateTaskRow(task));
                }
                else if (_inlineTaskEditor is not null && !TaskPanel.Children.Contains(_inlineTaskEditor))
                {
                    TaskPanel.Children.Insert(index, _inlineTaskEditor);
                }
            }

            if (completedToday.Count > 0)
            {
                var header = new TextBlock
                {
                    Text = $"今日已完成 · {completedToday.Count}",
                    FontSize = 12,
                    Margin = new Thickness(2, 10, 0, 2)
                };
                header.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
                TaskPanel.Children.Add(header);
                foreach (var finished in completedToday)
                {
                    if (finished.Id == _editingTaskId)
                    {
                        continue;
                    }

                    TaskPanel.Children.Add(CreateTaskRow(finished));
                }
            }
        }

        EmptyState.Visibility = visible.Count == 0 && completedToday.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Content = string.IsNullOrWhiteSpace(_widgetSearch) ? "＋ 暂无事项" : "没有匹配的待办";
        RefreshDayActions();
        if (IsMyDay) EmptyState.Visibility = Visibility.Collapsed;
        var remaining = candidates.Count - visible.Count(candidates.Contains);
        MoreTasksButton.Visibility = remaining > 0 ? Visibility.Visible : Visibility.Collapsed;
        MoreTasksButton.Content = remaining > 0 ? $"继续显示（还有 {remaining} 项）" : string.Empty;
    }

    private void RefreshWidgetSummary(IReadOnlyCollection<TodoTask> candidates)
    {
        var activeTasks = _runtime.State.Tasks
            .Where(task => !task.IsDeleted && !task.IsCompleted && task.ShowOnWidget)
            .ToList();
        var overdue = activeTasks.Count(task => task.IsOverdue);
        var viewLabel = _runtime.State.Settings.WidgetView switch
        {
            "myday" => "我的今天",
            "inbox" => "个人待整理",
            "today" => "今天",
            "overdue" => "逾期",
            "week" => "未来 7 天",
            "undated" => "无日期",
            _ => "全部"
        };
        if (!string.IsNullOrWhiteSpace(_runtime.State.Settings.WidgetProjectFilter))
        {
            viewLabel += " · " + _runtime.State.Settings.WidgetProjectFilter;
        }

        WidgetSummaryText.Text = candidates.Count == 0
            ? $"{viewLabel} · 暂无待办"
            : $"{viewLabel} · {candidates.Count} 项显示";
        if (!string.IsNullOrWhiteSpace(_widgetSearch))
        {
            WidgetSummaryText.Text += " · 搜索";
        }
        if (overdue > 0)
        {
            WidgetSummaryText.Text += $" · 逾期 {overdue}";
        }

        WidgetDateText.Text = DateTime.Today.ToString("M月d日 ddd", CultureInfo.GetCultureInfo("zh-CN"));
    }

    private IEnumerable<TodoTask> FilterTasks()
    {
        return ApplyWidgetNarrowing(TaskQueryService.Filter(_runtime.State.Tasks, _runtime.State.Settings.WidgetView, DateTime.Today, widget: true));
    }

    private IEnumerable<TodoTask> ApplyWidgetNarrowing(IEnumerable<TodoTask> tasks)
    {
        var project = _runtime.State.Settings.WidgetProjectFilter;
        return tasks.Where(task => TaskQueryService.MatchesProject(task, project) && TaskQueryService.MatchesQuery(task, _widgetSearch));
    }

    private IReadOnlyList<TodoTask> CompletedToday()
    {
        if (CalendarEnabled || !string.Equals(_runtime.State.Settings.WidgetView, "today", StringComparison.Ordinal))
        {
            return [];
        }

        var today = DateTime.Today;
        return ApplyWidgetNarrowing(_runtime.State.Tasks.Where(task =>
                !task.IsDeleted && task.ShowOnWidget && task.IsCompleted && task.CompletedAt?.Date == today))
            .OrderByDescending(task => task.CompletedAt)
            .Take(12)
            .ToList();
    }

    private IEnumerable<TodoTask> SortTasks(IEnumerable<TodoTask> tasks)
    {
        return TaskQueryService.Sort(tasks, IsMyDay ? "plan" : _runtime.State.Settings.TaskSort);
    }

    private string BuildTaskListSignature(IReadOnlyList<TodoTask> visible, IReadOnlyList<TodoTask> completedToday, bool hasInlineEditor)
    {
        var settings = _runtime.State.Settings;
        var now = DateTime.Now;
        var isDark = WidgetThemeCatalog.GetTheme(settings.WidgetTheme).Dark;
        var builder = new System.Text.StringBuilder(256);
        builder.Append(now.Date.Ticks).Append('|')
            .Append(isDark).Append('|')
            .Append(settings.TaskFontFamily).Append('|').Append(settings.TaskFontSize).Append('|')
            .Append(settings.TaskBold).Append('|').Append(settings.TaskItalic).Append('|')
            .Append(settings.Reminders.Highlight).Append('|').Append(settings.Reminders.HighlightColor).Append('|')
            .Append(_editingTaskId).Append('|').Append(hasInlineEditor).Append('|')
            .Append(_runtime.FocusedTaskId).Append('|').Append(_runtime.IsFocusRunning).Append('|');
        void AppendRow(TodoTask task)
        {
            var dueHighlight = settings.Reminders.Highlight && ReminderSchedule.IsDue(task, settings.Reminders, now);
            builder.Append(task.Id).Append(':')
                .Append(task.Title).Append(':')
                .Append(task.Project).Append(':')
                .Append(task.Category).Append(':')
                .Append(task.DueDate?.Ticks ?? -1).Append(':')
                .Append(task.StartDate?.Ticks ?? -1).Append(':')
                .Append(task.ReminderAt?.Ticks ?? -1).Append(':')
                .Append((int)task.Status).Append(':')
                .Append((int)task.Priority).Append(':')
                .Append(task.Progress).Append(':')
                .Append(task.StepCurrent).Append('/').Append(task.StepTotal).Append(':')
                .Append(task.NextStep?.Id).Append(':').Append(task.NextStep?.Title).Append(':')
                .Append(task.TrackedSeconds).Append(':')
                .Append(task.Plan?.Date.Ticks ?? -1).Append(':').Append(task.Plan?.StartMinute).Append(':')
                .Append(task.NeedsTriage).Append(':')
                .Append(dueHighlight).Append(';');
        }
        foreach (var task in visible) AppendRow(task);
        builder.Append("##");
        foreach (var task in completedToday) AppendRow(task);
        return builder.ToString();
    }

    private Border CreateInlineTaskEditor(TodoTask task)
    {
        var originalUpdatedAt = _runtime.State.InlineDrafts.TryGetValue(task.Id, out var existingDraft) ? existingDraft.OriginalUpdatedAt : task.UpdatedAt;
        var editor = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 10, 10, 11),
            Margin = new Thickness(0, 4, 0, 7),
            Tag = task
        };
        editor.SetResourceReference(Border.BackgroundProperty, "WidgetEditorBrush");
        editor.SetResourceReference(Border.BorderBrushProperty, "WidgetBorderBrush");
        var panel = new StackPanel();
        var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var heading = new TextBlock
        {
            Text = "直接编辑事项",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        header.Children.Add(heading);
        var cancelTop = TaskActionButton("×", "收起编辑，保留草稿");
        cancelTop.Click += (_, e) => { e.Handled = true; CloseInlineDraft(false); };
        Grid.SetColumn(cancelTop, 1);
        header.Children.Add(cancelTop);
        panel.Children.Add(header);

        var titleBox = EditorTextBox(task.Title);
        titleBox.ToolTip = "事项标题";
        titleBox.Margin = new Thickness(0, 0, 0, 7);
        panel.Children.Add(EditorField("标题", titleBox));

        var projectCategory = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        projectCategory.ColumnDefinitions.Add(new ColumnDefinition());
        projectCategory.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7) });
        projectCategory.ColumnDefinitions.Add(new ColumnDefinition());
        var projectBox = EditorTextBox(task.Project);
        projectBox.ToolTip = "事项 / 项目";
        var categoryBox = EditorTextBox(task.Category);
        categoryBox.ToolTip = "类别";
        projectCategory.Children.Add(EditorField("事项 / 项目", projectBox));
        var categoryField = EditorField("类别", categoryBox);
        Grid.SetColumn(categoryField, 2);
        projectCategory.Children.Add(categoryField);
        panel.Children.Add(projectCategory);

        var dates = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        dates.ColumnDefinitions.Add(new ColumnDefinition());
        dates.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7) });
        dates.ColumnDefinitions.Add(new ColumnDefinition());
        var startPicker = EditorDatePicker(task.StartDate);
        var duePicker = EditorDatePicker(task.DueDate);
        dates.Children.Add(EditorField("开始日期", startPicker));
        var dueField = EditorField("截止日期", duePicker);
        Grid.SetColumn(dueField, 2);
        dates.Children.Add(dueField);
        panel.Children.Add(dates);
        var repeatBox = CreateEditorCombo(RepeatRules.Choices.Select(choice => (choice.Label, (object)choice.Rule)).ToArray());
        SelectEditorChoice(repeatBox, task.Repeat);
        repeatBox.Margin = new Thickness(0, 0, 0, 7);
        panel.Children.Add(EditorField("重复", repeatBox));

        var statusPriority = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        statusPriority.ColumnDefinitions.Add(new ColumnDefinition());
        statusPriority.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7) });
        statusPriority.ColumnDefinitions.Add(new ColumnDefinition());
        var statusBox = CreateEditorCombo(
            ("未开始", (object)TodoStatus.NotStarted),
            ("进行中", (object)TodoStatus.InProgress),
            ("已完成", (object)TodoStatus.Completed),
            ("受阻", (object)TodoStatus.Blocked));
        SelectEditorChoice(statusBox, task.Status);
        var completionRequested = false;
        statusBox.SelectionChanged += (_, _) =>
            completionRequested = statusBox.SelectedItem is ComboBoxItem { Tag: TodoStatus.Completed };
        var priorityBox = CreateEditorCombo(
            ("低", (object)TodoPriority.Low),
            ("普通", (object)TodoPriority.Normal),
            ("高", (object)TodoPriority.High),
            ("紧急", (object)TodoPriority.Urgent));
        SelectEditorChoice(priorityBox, task.Priority);
        statusPriority.Children.Add(EditorField("状态", statusBox));
        var priorityField = EditorField("优先级", priorityBox);
        Grid.SetColumn(priorityField, 2);
        statusPriority.Children.Add(priorityField);
        panel.Children.Add(statusPriority);

        var progressRow = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        progressRow.ColumnDefinitions.Add(new ColumnDefinition());
        progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        var progressLabel = new TextBlock
        {
            Text = "进度",
            FontSize = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        progressLabel.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        progressRow.Children.Add(progressLabel);
        var progressSlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            TickFrequency = 10,
            IsSnapToTickEnabled = true,
            Value = task.Progress,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        };
        var progressText = new TextBlock
        {
            Text = $"{task.Progress}%",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        progressText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        progressSlider.ValueChanged += (_, e) => progressText.Text = $"{Math.Round(e.NewValue):0}%";
        Grid.SetColumn(progressSlider, 1);
        Grid.SetColumn(progressText, 2);
        progressRow.Children.Add(progressSlider);
        progressRow.Children.Add(progressText);
        panel.Children.Add(progressRow);

        var stepRow = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        stepRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        stepRow.ColumnDefinitions.Add(new ColumnDefinition());
        var stepLabel = new TextBlock
        {
            Text = "步骤",
            FontSize = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        stepLabel.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        stepRow.Children.Add(stepLabel);
        var steps = new Grid();
        steps.ColumnDefinitions.Add(new ColumnDefinition());
        steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        steps.ColumnDefinitions.Add(new ColumnDefinition());
        var currentStepBox = EditorTextBox(task.StepCurrent.ToString(CultureInfo.InvariantCulture));
        currentStepBox.ToolTip = "当前步骤";
        var totalStepBox = EditorTextBox(task.StepTotal.ToString(CultureInfo.InvariantCulture));
        currentStepBox.IsEnabled = totalStepBox.IsEnabled = task.Checklist.Count == 0;
        progressSlider.IsEnabled = task.StepTotal == 0;
        totalStepBox.TextChanged += (_, _) => progressSlider.IsEnabled = int.TryParse(totalStepBox.Text, out var count) && count == 0;
        totalStepBox.ToolTip = "总步骤（0 表示不使用步骤）";
        var slash = new TextBlock
        {
            Text = "/",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        slash.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        steps.Children.Add(currentStepBox);
        Grid.SetColumn(slash, 1);
        steps.Children.Add(slash);
        Grid.SetColumn(totalStepBox, 2);
        steps.Children.Add(totalStepBox);
        Grid.SetColumn(steps, 1);
        stepRow.Children.Add(steps);
        panel.Children.Add(stepRow);

        var notesBox = EditorTextBox(task.Notes);
        notesBox.AcceptsReturn = true;
        notesBox.TextWrapping = TextWrapping.Wrap;
        notesBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        notesBox.Height = 58;
        notesBox.ToolTip = "备注";
        notesBox.Margin = new Thickness(0, 0, 0, 7);
        panel.Children.Add(EditorField("备注", notesBox));

        var showOnWidget = new CheckBox
        {
            Content = "显示在悬浮窗",
            IsChecked = task.ShowOnWidget,
            FontSize = 10,
            Margin = new Thickness(0, 0, 0, 7)
        };
        showOnWidget.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        panel.Children.Add(showOnWidget);

        var errorText = new TextBlock
        {
            Foreground = TextOpacityBrush(Color.FromRgb(177, 49, 65)),
            FontSize = 10,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 7)
        };
        panel.Children.Add(errorText);

        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var hint = new TextBlock
        {
            Text = "常用字段可直接保存，↗ 可查看完整详情",
            FontSize = 9,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        footer.Children.Add(hint);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var cancel = new Button
        {
            Style = (Style)FindResource("PanelButton"),
            Content = "放弃",
            Padding = new Thickness(9, 5, 9, 5),
            Margin = new Thickness(0, 0, 5, 0)
        };
        cancel.Click += (_, e) => { e.Handled = true; CloseInlineDraft(true); };
        var save = new Button
        {
            Style = (Style)FindResource("PanelButton"),
            Content = "保存",
            Padding = new Thickness(11, 5, 11, 5),
            Background = new SolidColorBrush(Color.FromArgb(208, 76, 205, 190)),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0)
        };
        save.SetResourceReference(Control.ForegroundProperty, "WidgetDarkTextBrush");
        save.Click += (_, e) =>
        {
            e.Handled = true;
            SaveInlineTask(
                task,
                originalUpdatedAt,
                titleBox,
                projectBox,
                categoryBox,
                startPicker,
                duePicker,
                repeatBox.SelectedItem is ComboBoxItem { Tag: RepeatRule selectedRepeat } ? selectedRepeat : task.Repeat,
                statusBox,
                priorityBox,
                progressSlider,
                currentStepBox,
                totalStepBox,
                notesBox,
                showOnWidget,
                completionRequested,
                errorText);
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        Grid.SetColumn(buttons, 1);
        footer.Children.Add(buttons);
        panel.Children.Add(footer);
        editor.Child = panel;
        ConnectInlineDraft(task, editor, originalUpdatedAt);
        Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(_inlineTaskEditor, editor) && editor.IsLoaded)
            {
                titleBox.Focus();
                titleBox.SelectAll();
            }
        }, DispatcherPriority.Input);
        return editor;
    }

    private void SaveInlineTask(
        TodoTask task,
        DateTime originalUpdatedAt,
        TextBox titleBox,
        TextBox projectBox,
        TextBox categoryBox,
        DatePicker startPicker,
        DatePicker duePicker,
        RepeatRule repeat,
        ComboBox statusBox,
        ComboBox priorityBox,
        Slider progressSlider,
        TextBox currentStepBox,
        TextBox totalStepBox,
        TextBox notesBox,
        CheckBox showOnWidget,
        bool completionRequested,
        TextBlock errorText)
    {
        var currentTask = _runtime.State.Tasks.FirstOrDefault(item => item.Id == task.Id);
        if (currentTask is null)
        {
            _editingTaskId = null;
            Refresh();
            return;
        }
        task = currentTask;
        if (task.UpdatedAt != originalUpdatedAt)
        {
            ShowInlineError(errorText, "此事项已在其他窗口修改。草稿仍保留；请先复制需要的内容，再点“放弃”并重新打开，避免覆盖新内容。", titleBox);
            return;
        }
        foreach (var picker in new[] { startPicker, duePicker })
        {
            if (!string.IsNullOrWhiteSpace(picker.Text) && !DateTime.TryParse(picker.Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out _))
            { ShowInlineError(errorText,"日期格式无效，请重新选择日期。",picker); return; }
        }

        var requestedStatus = statusBox.SelectedItem is ComboBoxItem { Tag: TodoStatus selectedStatus }
            ? selectedStatus
            : task.Status;
        var priority = priorityBox.SelectedItem is ComboBoxItem { Tag: TodoPriority selectedPriority }
            ? selectedPriority
            : task.Priority;

        var wasCompleted=task.IsCompleted;
        if (!task.TryApplyEdit(
                titleBox.Text,
                currentStepBox.Text,
                totalStepBox.Text,
                startPicker.SelectedDate,
                duePicker.SelectedDate,
                requestedStatus,
                (int)Math.Round(progressSlider.Value),
                completionRequested,
                out var error))
        {
            Control focusTarget = error.PropertyName switch
            {
                nameof(TodoTask.Title) => titleBox,
                nameof(TodoTask.DueDate) => duePicker,
                _ => totalStepBox
            };
            ShowInlineError(errorText, error.Message, focusTarget);
            return;
        }

        if (task.Repeat != repeat)
        {
            task.Repeat = repeat;
            task.SyncRepeatAnchor();
        }

        task.Project = projectBox.Text.Trim();
        task.Category = categoryBox.Text.Trim();
        task.Priority = priority;
        task.Notes = notesBox.Text.Trim();
        task.ShowOnWidget = showOnWidget.IsChecked == true;
        task.UpdatedAt = DateTime.Now;
        _runtime.CommitTaskChange(task, wasCompleted, "内联编辑");
        _runtime.State.InlineDrafts.Remove(task.Id);
        _editingTaskId = null;
        _runtime.SaveAndRefresh();
    }

    private static void ShowInlineError(TextBlock errorText, string message, Control focusTarget)
    {
        errorText.Text = message;
        errorText.Visibility = Visibility.Visible;
        focusTarget.Focus();
    }

    private TextBox EditorTextBox(string value)
        => new()
        {
            Text = value,
            Style = (Style)FindResource("GlassTextBox"),
            MinHeight = 40,
            Padding = new Thickness(10, 0, 10, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };

    private StackPanel EditorField(string label, Control control)
    {
        var field = new StackPanel();
        var caption = new TextBlock
        {
            Text = label,
            FontSize = 9,
            Margin = new Thickness(0, 0, 0, 3)
        };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        field.Children.Add(caption);
        field.Children.Add(control);
        return field;
    }

    private DatePicker EditorDatePicker(DateTime? value)
    {
        var picker = new DatePicker
        {
            SelectedDate = value,
            MinHeight = 40,
            BorderThickness = new Thickness(1),
            ToolTip = "日期（点击日历可修改，留空表示不设置）"
        };
        picker.SetResourceReference(Control.ForegroundProperty, "DateTextBrush");
        picker.SetResourceReference(Control.BackgroundProperty, "DateSurfaceBrush");
        picker.SetResourceReference(Control.BorderBrushProperty, "WidgetBorderBrush");
        return picker;
    }

    private static ComboBox CreateEditorCombo(params (string Label, object Value)[] choices)
    {
        var box = new ComboBox();
        foreach (var (label, value) in choices)
        {
            box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        }
        return box;
    }

    private static void SelectEditorChoice(ComboBox box, object value)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => Equals(item.Tag, value));
    }

    private void ToggleQuickAdd_Click(object sender, RoutedEventArgs e)
    {
        _returnCaptureFocus = null;
        if (!_quickOpen) _personalOpen = true;
        _quickOpen = !_quickOpen;
        _settingsOpen = false;
        _shortcutsOpen = false;
        Refresh();
        if (_quickOpen)
        {
            Dispatcher.BeginInvoke(() => QuickTitleBox.Focus());
        }
        e.Handled = true;
    }

    private void ToggleSettings_Click(object sender, RoutedEventArgs e)
    {
        _returnCaptureFocus = null;
        _settingsOpen = !_settingsOpen;
        _quickOpen = false;
        _shortcutsOpen = false;
        Refresh();
        e.Handled = true;
    }

    private void ToggleShortcuts_Click(object sender, RoutedEventArgs e)
    {
        _returnCaptureFocus = null;
        _shortcutsOpen = !_shortcutsOpen;
        _quickOpen = false;
        _settingsOpen = false;
        Refresh();
        e.Handled = true;
    }

    private void SaveQuickTask_Click(object sender, RoutedEventArgs e) => SaveQuickTask();

    private void SaveQuickTask()
    {
        if (string.IsNullOrWhiteSpace(QuickTitleBox.Text))
        {
            QuickDateError.Text = "请先填写待办标题。";
            QuickDateError.Visibility = Visibility.Visible;
            QuickTitleBox.Focus();
            return;
        }
        if (_quickCustomDue && (_quickDateInvalid || !_quickDueDate.HasValue))
        {
            QuickDateError.Text = "请选择有效的到期日期。";
            QuickDateError.Visibility = Visibility.Visible;
            QuickDueDatePicker.Focus();
            return;
        }
        string? source = null;
        if (!string.IsNullOrWhiteSpace(QuickSourceBox.Text) && !ShortcutTarget.TryCaptureSource(QuickSourceBox.Text, out source))
        {
            QuickDateError.Text = "来源需为本机完整路径或 http/https 网页地址。";
            QuickDateError.Visibility = Visibility.Visible;
            QuickSourceExpander.IsExpanded = true;
            QuickSourceBox.Focus();
            return;
        }
        var parsed = ReadQuickInput(_literalFields);
        if (_returnCaptureFocus is null) _personalOpen = true;
        ClearQuickDraft();
        _quickOpen = false;
        var added = _runtime.AddQuickTask(parsed, source);
        var message = added.NeedsTriage ? "已放入个人待整理：" : FilterTasks().Any(t => t.Id == added.Id) ? "已添加：" : "已添加，当前筛选未显示：";
        _runtime.Announce(message + added.Title, added.Id);
        FinishHotkeyCapture();
    }

    private void QuickTitleBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SaveQuickTask();
        }
    }

    private void QuickDue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string value }) return;
        _quickCustomDue = value == "custom";
        _literalFields &= ~QuickField.Deadline;
        _quickDueDays = value is "none" or "custom" ? null : int.Parse(value, CultureInfo.InvariantCulture);
        _quickDateInvalid = false;
        QuickDateError.Visibility = Visibility.Collapsed;
        UpdateQuickDueChips();
        SaveQuickDraft();
        if (_quickCustomDue) QuickDueDatePicker.IsDropDownOpen = true;
    }

    private void UpdateQuickDueChips()
    {
        HighlightDueChip(QuickDueToday, !_quickCustomDue && _quickDueDays == 0);
        HighlightDueChip(QuickDueTomorrow, !_quickCustomDue && _quickDueDays == 1);
        HighlightDueChip(QuickDueNone, !_quickCustomDue && _quickDueDays is null);
        HighlightDueChip(QuickDueCustom, _quickCustomDue);
        if (_quickDateInvalid) return;
        _updatingQuickDue = true;
        try { QuickDueDatePicker.SelectedDate = _quickCustomDue ? _quickDueDate : _quickDueDays.HasValue ? DateTime.Today.AddDays(_quickDueDays.Value) : null; }
        finally { _updatingQuickDue = false; }
    }

    private void QuickDueDatePicker_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _updatingQuickDue || _restoringDraft) return;
        _quickCustomDue = true;
        _literalFields &= ~QuickField.Deadline;
        _quickDueDays = null;
        _quickDueDate = QuickDueDatePicker.SelectedDate?.Date;
        _quickDateInvalid = false;
        QuickDateError.Visibility = Visibility.Collapsed;
        UpdateQuickDueChips();
        SaveQuickDraft();
    }

    private void QuickDueDatePicker_DateValidationError(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        _quickCustomDue = true;
        _quickDateInvalid = true;
        QuickDateError.Visibility = Visibility.Visible;
        SaveQuickDraft();
    }

    private void DragGrip_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_runtime.State.Settings.WidgetLocked) return;
        Left += e.HorizontalChange;
        Top += e.VerticalChange;
        e.Handled = true;
    }

    private void DragGrip_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_runtime.State.Settings.WidgetLocked) return;
        RepositionToVisibleDesktop();
        _positionSaveTimer.Stop();
        _runtime.PersistWidgetPosition(Left, Top);
    }

    private void DragGrip_KeyDown(object sender, KeyEventArgs e)
    {
        if (_runtime.State.Settings.WidgetLocked) return;
        var amount = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? 1 : 10;
        switch (e.Key) { case Key.Left: Left -= amount; break; case Key.Right: Left += amount; break; case Key.Up: Top -= amount; break; case Key.Down: Top += amount; break; default: return; }
        RepositionToVisibleDesktop();
        e.Handled = true;
    }

    private void HighlightDueChip(Button button, bool selected)
    {
        if (selected)
        {
            button.Background = new SolidColorBrush(WithOpacity(
                Color.FromRgb(60, 197, 184),
                _runtime.State.Settings.ContentOpacityPercent,
                0.78));
        }
        else
        {
            button.SetResourceReference(Control.BackgroundProperty, "WidgetControlBrush");
        }
        button.SetResourceReference(Control.ForegroundProperty, selected ? "WidgetDarkTextBrush" : "TextBrush");
        button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void SettingSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        var previousView = _runtime.State.Settings.WidgetView;
        var previousProject = _runtime.State.Settings.WidgetProjectFilter;
        var previousSort = _runtime.State.Settings.TaskSort;
        var previousHotkey = _runtime.State.Settings.QuickCaptureHotkey;
        if (ThemeBox.SelectedItem is ComboBoxItem theme) _runtime.State.Settings.WidgetTheme = theme.Tag?.ToString() ?? "ink";
        if (ViewBox.SelectedItem is ComboBoxItem view) _runtime.State.Settings.WidgetView = view.Tag?.ToString() ?? "all";
        if (SortBox.SelectedItem is ComboBoxItem sort) _runtime.State.Settings.TaskSort = sort.Tag?.ToString() ?? "smart";
        if (ProjectBox.SelectedItem is ComboBoxItem project) _runtime.State.Settings.WidgetProjectFilter = project.Tag?.ToString() ?? string.Empty;
        if (WorkspaceModeBox.SelectedItem is ComboBoxItem mode) _runtime.State.Settings.WorkspaceMode = mode.Tag?.ToString() ?? "auto";
        if (QuickHotkeyBox.SelectedItem is ComboBoxItem hotkey)
        {
            var nextHotkey = hotkey.Tag?.ToString() ?? "Ctrl+Alt+N";
            if (!string.Equals(previousHotkey, nextHotkey, StringComparison.OrdinalIgnoreCase))
            {
                _runtime.ApplyQuickCaptureHotkey(nextHotkey);
                return;
            }
        }
        if (previousView != _runtime.State.Settings.WidgetView
            || previousProject != _runtime.State.Settings.WidgetProjectFilter
            || previousSort != _runtime.State.Settings.TaskSort)
        {
            _listVisibleLimit = 12;
        }
        _runtime.SaveAndRefresh();
    }

    private void HideSummaryCard_Click(object sender, RoutedEventArgs e)
    {
        _runtime.State.Settings.WidgetSummaryVisible = false;
        _runtime.SaveAndRefresh();
        e.Handled = true;
    }

    private void ToggleSummaryVisibility_Click(object sender, RoutedEventArgs e)
    {
        _runtime.State.Settings.WidgetSummaryVisible = !_runtime.State.Settings.WidgetSummaryVisible;
        _runtime.SaveAndRefresh();
        e.Handled = true;
    }

    private void WidgetSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        _widgetSearch = WidgetSearchBox.Text;
        _listVisibleLimit = 12;
        RefreshTasks();
    }

    private void ClearWidgetSearch_Click(object sender, RoutedEventArgs e)
    {
        WidgetSearchBox.Clear();
        _widgetSearch = string.Empty;
        WidgetSearchPanel.Visibility = Visibility.Collapsed;
        RefreshTasks();
        e.Handled = true;
    }

    private void ShowWidgetSearch()
    {
        _personalOpen = true;
        RefreshTasks();
        RefreshJobSurface();
        WidgetSearchPanel.Visibility = Visibility.Visible;
        WidgetSearchBox.Focus();
        WidgetSearchBox.SelectAll();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            ShowWidgetSearch();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z && Keyboard.FocusedElement is not TextBox)
        {
            _runtime.UndoLastAction();
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Escape) return;
        if (!_quickOpen && WidgetSearchPanel.Visibility == Visibility.Visible && (WidgetSearchBox.IsKeyboardFocused || !string.IsNullOrEmpty(WidgetSearchBox.Text)))
        {
            WidgetSearchBox.Clear();
            _widgetSearch = string.Empty;
            WidgetSearchPanel.Visibility = Visibility.Collapsed;
            RefreshTasks();
            e.Handled = true;
            return;
        }
        var openChoices=LogicalDescendants(this).OfType<ComboBox>().FirstOrDefault(x=>x.IsDropDownOpen);
        if(openChoices is not null) { openChoices.IsDropDownOpen=false;e.Handled=true;return; }
        if (QuickDueDatePicker.IsDropDownOpen) { QuickDueDatePicker.IsDropDownOpen=false; e.Handled=true; return; }
        var openCalendar = _inlineTaskEditor is null ? null : LogicalDescendants(_inlineTaskEditor).OfType<DatePicker>().FirstOrDefault(x=>x.IsDropDownOpen);
        if (openCalendar is not null) { openCalendar.IsDropDownOpen=false;e.Handled=true;return; }
        if (_quickOpen || _settingsOpen || _shortcutsOpen) { _quickOpen=false;_settingsOpen=false;_shortcutsOpen=false;SaveQuickDraft();_runtime.PersistState();Refresh();FinishHotkeyCapture(); }
        else if (_editingTaskId.HasValue) CloseInlineDraft(false);
        e.Handled=true;
    }

    private void Surface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_runtime.State.Settings.WidgetLocked || e.LeftButton != MouseButtonState.Pressed) return;
        if (FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null
            || FindAncestor<Thumb>(e.OriginalSource as DependencyObject) is not null
            || FindAncestor<DatePicker>(e.OriginalSource as DependencyObject) is not null
            || FindAncestor<TextBox>(e.OriginalSource as DependencyObject) is not null
            || FindAncestor<Slider>(e.OriginalSource as DependencyObject) is not null
            || FindAncestor<ComboBox>(e.OriginalSource as DependencyObject) is not null
            || FindAncestor<Border>(e.OriginalSource as DependencyObject) is { Tag: TodoTask })
        {
            return;
        }
        DragMove();
    }

    private static T? FindAncestor<T>(DependencyObject? item) where T : DependencyObject
    {
        while (item is not null)
        {
            if (item is T match) return match;
            item = VisualTreeHelper.GetParent(item);
        }
        return null;
    }

    private void Window_LocationChanged(object? sender, EventArgs e)
    {
        if (_isInitializing || _runtime.IsExiting) return;
        UpdateAvailableSpace();
        _positionSaveTimer.Stop();
        _positionSaveTimer.Start();
    }

    public void RepositionToVisibleDesktop() { UpdateAvailableSpace(); DesktopLayout.ClampWindow(this); }

    private void LockButton_Click(object sender, RoutedEventArgs e) => _runtime.ToggleWidgetLock();
    private void AlwaysOnTop_Click(object sender, RoutedEventArgs e) => _runtime.ToggleAlwaysOnTop();
    private void StartWithWindows_Click(object sender, RoutedEventArgs e) => _runtime.ToggleStartWithWindows();
    private void AddNote_Click(object sender, RoutedEventArgs e) => _runtime.CreateNote();
    private void ReminderSettings_Click(object sender, RoutedEventArgs e) => new ReminderSettingsWindow(_runtime) { Owner = this }.ShowDialog();
    private void StopReminder_Click(object sender, RoutedEventArgs e) => _runtime.StopReminder();
    private void Typography_Click(object sender, RoutedEventArgs e) => new TypographyWindow(_runtime) { Owner = this }.ShowDialog();

    private void AddShortcut_Click(object sender, RoutedEventArgs e) => _runtime.CreateShortcut();
    private void OpenManagement_Click(object sender, RoutedEventArgs e) => _runtime.ShowManagementWindow();
    private void WorkspaceSearch_Click(object sender, RoutedEventArgs e) => _runtime.ShowWorkspaceSearch(this);
    private void Hide_Click(object sender, RoutedEventArgs e) => _runtime.SetWidgetVisibility(false);
    private void Exit_Click(object sender, RoutedEventArgs e) => _runtime.ConfirmAndRequestExit(this);

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_runtime.IsExiting)
        {
            e.Cancel = true;
            _runtime.SetWidgetVisibility(false);
        }
        else
        {
        _runtime.StateChanged -= Runtime_StateChanged;
        _runtime.SaveStatusChanged -= Runtime_SaveStatusChanged;
        _runtime.FocusChanged -= Runtime_FocusChanged;
        }
    }
}

