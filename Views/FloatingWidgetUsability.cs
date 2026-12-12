using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;
public partial class FloatingWidgetWindow
{
    private void ShortcutScroll_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (FavoriteShortcutScroll.ScrollableWidth <= 0) return;
        FavoriteShortcutScroll.ScrollToHorizontalOffset(FavoriteShortcutScroll.HorizontalOffset - e.Delta);
        e.Handled = true;
    }
    private void PreviousShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (PreviousShortcutButton.IsEnabled) FavoriteShortcutScroll.ScrollToHorizontalOffset(FavoriteShortcutScroll.HorizontalOffset - Math.Max(38, FavoriteShortcutScroll.ViewportWidth));
    }
    private void NextShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (NextShortcutButton.IsEnabled) FavoriteShortcutScroll.ScrollToHorizontalOffset(FavoriteShortcutScroll.HorizontalOffset + Math.Max(38, FavoriteShortcutScroll.ViewportWidth));
    }
    private void ShortcutScroll_Changed(object sender, ScrollChangedEventArgs e) => UpdateShortcutNavigation();
    private void ShortcutViewport_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateShortcutNavigation();
    private void UpdateShortcutNavigation()
    {
        if (NextShortcutButton is null || ShortcutViewport.ActualWidth <= 0) return;
        // Compare against the whole slot, not the width reduced by visible arrows.
        // Otherwise two arrows can keep each other visible after the icons fit again.
        var overflow = FavoriteShortcutScroll.ExtentWidth > ShortcutViewport.ActualWidth + 0.5;
        PreviousShortcutButton.Visibility = NextShortcutButton.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        PreviousShortcutButton.IsEnabled = overflow && FavoriteShortcutScroll.HorizontalOffset > 0.5;
        NextShortcutButton.IsEnabled = overflow && FavoriteShortcutScroll.HorizontalOffset < FavoriteShortcutScroll.ScrollableWidth - 0.5;
        if (!overflow && FavoriteShortcutScroll.HorizontalOffset > 0) FavoriteShortcutScroll.ScrollToHome();
    }
    public void DiscardEditorsForRestore()
    {
        _draftTimer.Stop(); _editingTaskId = null; _inlineTaskEditor = null; _quickOpen = false;
        _taskRows.Clear();
        _returnCaptureFocus = null;
        _restoringDraft = true; QuickTitleBox.Clear(); QuickProjectBox.Clear(); QuickSourceBox.Clear(); _restoringDraft = false;
    }
    internal void CapturePendingChanges()
    {
        // Draft edits already live in State; capture a move still inside its debounce interval.
        _draftTimer.Stop();
        if (!_positionSaveTimer.IsEnabled) return;
        _positionSaveTimer.Stop();
        _runtime.State.Settings.WidgetLeft = Left;
        _runtime.State.Settings.WidgetTop = Top;
    }
    public void ShowQuickCapture()
    {
        _quickOpen = true;
        _settingsOpen = _shortcutsOpen = false;
        _runtime.SetWidgetVisibility(true);
        Activate();
        FocusManager.SetFocusedElement(this, QuickTitleBox);
        // A freshly shown panel may not have a presentation source until the layout pass.
        Dispatcher.BeginInvoke(() =>
        {
            if (_quickOpen && IsActive) QuickTitleBox.Focus();
        }, DispatcherPriority.Input);
    }
    public void ShowSettingsPanel()
    {
        _returnCaptureFocus = null;
        _runtime.SetWidgetVisibility(true); _settingsOpen = true; _quickOpen = false; _shortcutsOpen = false;
        Refresh(); Activate();
    }
    private void DesktopShortcut_DragOver(object sender,System.Windows.DragEventArgs e)
    {
        if(!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))return;
        e.Effects=System.Windows.DragDropEffects.Copy;e.Handled=true;
    }
    private void DesktopShortcut_Drop(object sender,System.Windows.DragEventArgs e)
    {
        if(e.Data.GetData(System.Windows.DataFormats.FileDrop) is not string[] paths || paths.Length==0)return;
        e.Handled=true;
        if (IsIntakeDrop(e)) { _runtime.IngestJobPaths(paths); return; }
        if(paths.Length!=1){ThemedMessageBox.Show(this,"请每次拖入一个桌面图标。","添加快捷启动");return;}
        var editor=new ShortcutEditorWindow(null){Owner=this};editor.ImportShortcutPath(paths[0]);
if(editor.ShowDialog()==true && editor.Result is not null){_runtime.State.Shortcuts.Add(editor.Result);_runtime.PinShortcut(editor.Result);_runtime.Announce("已添加快捷启动："+editor.Result.Name);}
    }

    private bool _restoringDraft;
    private readonly DispatcherTimer _draftTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private void InitializeUsability()
    {
        _draftTimer.Tick += (_,_) => { _draftTimer.Stop(); _runtime.PersistState(); };
        RestoreQuickDraft();
        QuickTitleBox.TextChanged += (_,_) => SaveQuickDraft();
        QuickProjectBox.TextChanged += (_,_) => SaveQuickDraft();
        QuickSourceBox.TextChanged += (_,_) => SaveQuickDraft();
        IsVisibleChanged += (_, _) => { if (!IsVisible) _returnCaptureFocus = null; };
        Closed += (_,_) => CapturePendingChanges();
        Loaded += (_,_) => UpdateAvailableSpace();
        SizeChanged += (_,_) => UpdateAvailableSpace();
    }
    internal void RestoreQuickDraft()
    {
        var draft = _runtime.State.QuickDraft;
        _restoringDraft = true;
        QuickTitleBox.Text = draft.Title; QuickProjectBox.Text = draft.Project;
        QuickSourceBox.Text = draft.SourceTarget ?? "";
        QuickSourceExpander.IsExpanded = QuickSourceBox.Text.Length > 0;
        _literalFields = draft.LiteralFields;
        _quickDueDays = draft.RelativeDays;
        if (_quickDueDays == 0 && !draft.Custom && string.IsNullOrEmpty(draft.Title) && string.IsNullOrEmpty(draft.Project))
            _quickDueDays = null; // Empty drafts saved by older versions defaulted to today.
        _quickCustomDue = draft.Custom; _quickDueDate = draft.Date;
        _quickDateInvalid = draft.InvalidDate;
        QuickDueDatePicker.SelectedDate = draft.Date;
        if (draft.InvalidDate) QuickDueDatePicker.Text = draft.DateText;
        else if (draft.Date is null) QuickDueDatePicker.Text = "";
        _restoringDraft = false;
        RefreshQuickPreview();
    }
    private void SaveQuickDraft()
    {
        if (_restoringDraft || _isInitializing) return;
        _runtime.State.QuickDraft = new() { Title = QuickTitleBox.Text, Project = QuickProjectBox.Text, RelativeDays = _quickDueDays,
            Custom = _quickCustomDue, Date = _quickDueDate, DateText = QuickDueDatePicker.Text, InvalidDate = _quickDateInvalid,
            LiteralFields = _literalFields, SourceTarget = QuickSourceBox.Text };
        RefreshQuickPreview();
        _draftTimer.Stop(); _draftTimer.Start();
    }
    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) { yield return child; foreach(var next in LogicalDescendants(child)) yield return next; }
    }
    private void ConnectInlineDraft(TodoTask task, Border editor, DateTime originalVersion)
    {
        var controls = LogicalDescendants(editor).OfType<Control>().ToArray();
        var boxes = controls.OfType<TextBox>().ToArray(); var dates = controls.OfType<DatePicker>().ToArray();
        var choices = controls.OfType<ComboBox>().ToArray(); var progress = controls.OfType<Slider>().First(); var check = controls.OfType<CheckBox>().First();
        foreach(var date in dates) date.DateValidationError += (_,e) => e.ThrowException = false;
        if (_runtime.State.InlineDrafts.TryGetValue(task.Id, out var draft))
        {
            _restoringDraft = true;
            try {
                for(int i=0;i<Math.Min(boxes.Length,draft.Text.Length);i++) boxes[i].Text=draft.Text[i];
                for(int i=0;i<Math.Min(dates.Length,draft.Dates.Length);i++) dates[i].Text=draft.Dates[i];
                for(int i=0;i<Math.Min(choices.Length,draft.Choices.Length);i++) choices[i].SelectedIndex=draft.Choices[i];
                progress.Value=draft.Progress; check.IsChecked=draft.ShowOnWidget;
            } finally { _restoringDraft=false; }
        }
        void Capture()
        {
            if (_restoringDraft || _editingTaskId != task.Id) return;
            _runtime.State.InlineDrafts[task.Id] = new() { OriginalUpdatedAt=originalVersion, Text=boxes.Select(x=>x.Text).ToArray(),
                Dates=dates.Select(x=>x.Text).ToArray(), Choices=choices.Select(x=>x.SelectedIndex).ToArray(), Progress=progress.Value, ShowOnWidget=check.IsChecked==true };
            _draftTimer.Stop(); _draftTimer.Start();
        }
        editor.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>Capture()));
        editor.AddHandler(Selector.SelectionChangedEvent,new SelectionChangedEventHandler((_,_)=>Capture()));
        progress.ValueChanged+=(_,_)=>Capture();check.Click+=(_,_)=>Capture();
    }
    private void CloseInlineDraft(bool discard)
    {
        if (_editingTaskId is { } id && discard) _runtime.State.InlineDrafts.Remove(id);
        _editingTaskId=null; _inlineTaskEditor=null;
        _draftTimer.Stop(); _runtime.PersistState(); Refresh();
    }
    private void RestoreAppearance_Click(object sender,RoutedEventArgs e) => _runtime.RestoreReadableAppearance();
    private void ExportWorkspace_Click(object sender, RoutedEventArgs e) => _runtime.ExportWorkspace(this);
    private void ImportWorkspace_Click(object sender, RoutedEventArgs e) => _runtime.ImportWorkspace(this);
    private void ToolbarReadable_Click(object sender,RoutedEventArgs e)
    {
        _runtime.State.Settings.KeepToolbarReadable=ToolbarReadable.IsChecked==true; _runtime.SaveAndRefresh();
    }
    private void UndoNotice_Click(object sender,RoutedEventArgs e)=>_runtime.UndoLastAction();
    private void ViewNotice_Click(object sender,RoutedEventArgs e)
    {
        if (_runtime.State.Tasks.FirstOrDefault(t=>t.Id==_runtime.NoticeTaskId) is { } task) _runtime.OpenTaskInManagement(task);
    }
    private void DismissNotice_Click(object sender,RoutedEventArgs e)=>_runtime.Announce("");
    private void DiscardQuickDraft_Click(object sender,RoutedEventArgs e)
    {
        ClearQuickDraft(); _runtime.PersistState(); Refresh();
    }
    private void ResumeDraft_Click(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu();
        foreach(var task in _runtime.State.Tasks.Where(t=>_runtime.State.InlineDrafts.ContainsKey(t.Id)))
        {
            var item=new MenuItem { Header=task.Title };item.Click+=(_,_)=>BeginInlineEdit(task);menu.Items.Add(item);
        }
        menu.PlacementTarget=ResumeDraftButton;menu.IsOpen=true;
    }
    private void RefreshNotice(object? sender, EventArgs e)
    {
        NoticePanel.Visibility = string.IsNullOrEmpty(_runtime.Notice) ? Visibility.Collapsed : Visibility.Visible;
        NoticeText.Text = _runtime.Notice;
        NoticeUndo.Visibility = _runtime.CanUndo ? Visibility.Visible : Visibility.Collapsed;
        NoticeUndo.Content = _runtime.UndoLabel;
        NoticeView.Visibility = _runtime.NoticeTaskId.HasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshUsability()
    {
        ToolbarReadable.IsChecked=_runtime.State.Settings.KeepToolbarReadable;
        ToolbarActions.SetResourceReference(TextBlock.ForegroundProperty,"TextBrush");
        var menu=((SolidColorBrush)Application.Current.Resources["TextBrush"]).Color;
        if (_runtime.State.Settings.KeepToolbarReadable && TypographySettings.Contrast(menu,Color.FromRgb(244,247,251))<4.5) menu=Color.FromRgb(36,52,75);
        var toolbarColor=_runtime.State.Settings.KeepToolbarReadable ? menu : WithOpacity(menu,_runtime.State.Settings.TextOpacityPercent);
        ToolbarActions.Resources["TextBrush"]=new SolidColorBrush(toolbarColor);
        ToolbarActions.Background=_runtime.State.Settings.KeepToolbarReadable ? new SolidColorBrush(Color.FromArgb(245,244,247,251)) : Brushes.Transparent;
        DragGrip.ApplyTemplate(); if (DragGrip.Template.FindName("LockGlyph", DragGrip) is TextBlock lockGlyph) lockGlyph.Visibility=_runtime.State.Settings.WidgetLocked?Visibility.Visible:Visibility.Collapsed;
        if (DragGrip.Template.FindName("GripDots", DragGrip) is Canvas gripDots) gripDots.Visibility=_runtime.State.Settings.WidgetLocked?Visibility.Collapsed:Visibility.Visible;
        RefreshNotice(this, EventArgs.Empty);
        ShortcutCount.Text=$"快捷项 · 常用 {_favoriteSnapshot.Length} / 全部 {_runtime.State.Shortcuts.Count}";
        DraftHint.Text=_runtime.State.InlineDrafts.Count>0 ? $"{_runtime.State.InlineDrafts.Count} 项编辑草稿已保留，点开原事项继续" : "";
        DraftHint.Visibility=string.IsNullOrEmpty(DraftHint.Text)?Visibility.Collapsed:Visibility.Visible;
        ResumeDraftButton.Visibility=DraftHint.Visibility;
        var projectLabel = (ProjectBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var projectText = string.IsNullOrWhiteSpace(projectLabel) || projectLabel == "全部项目" ? "" : " · " + projectLabel;
        var sortLabel = IsMyDay ? "手选顺序" : (SortBox.SelectedItem as ComboBoxItem)?.Content;
        FilterExpander.Header=$"筛选：{(ViewBox.SelectedItem as ComboBoxItem)?.Content}{projectText} · 排序：{sortLabel}";
        UpdateAvailableSpace();
    }
    private bool _updatingSpace;
    private bool _settingsLayoutOpen;
    private double _settingsOriginalWidth, _settingsOriginalLeft, _settingsOriginalMinWidth, _settingsExpandedWidth, _settingsExpandedLeft;
    private void UpdateSettingsLayout()
    {
        if (_settingsLayoutOpen != _settingsOpen)
        {
            _settingsLayoutOpen = _settingsOpen;
            if (_settingsOpen)
            {
                _settingsOriginalWidth = Width; _settingsOriginalLeft = Left; _settingsOriginalMinWidth = MinWidth;
                var area = DesktopLayout.WorkAreaForWindow(this);
                MinWidth = Math.Max(MinWidth, Math.Min(720, area.Width - 16));
                Width = Math.Max(Width, MinWidth);
                RepositionToVisibleDesktop();
                _settingsExpandedWidth = Width; _settingsExpandedLeft = Left;
            }
            else
            {
                MinWidth = _settingsOriginalMinWidth;
                if (Math.Abs(Width - _settingsExpandedWidth) < 0.5) Width = _settingsOriginalWidth;
                if (Math.Abs(Left - _settingsExpandedLeft) < 0.5) Left = _settingsOriginalLeft;
                RepositionToVisibleDesktop();
            }
        }
        SettingsColumn.Width = new GridLength(_settingsOpen ? 280 : 0);
        SettingsPanel.Visibility = _settingsOpen ? Visibility.Visible : Visibility.Collapsed;
        SettingsButton.ToolTip = _settingsOpen ? "收起设置" : "打开设置（与内容并排显示）";
    }
    private void UpdateAvailableSpace()
    {
        if(!IsLoaded || _updatingSpace) return;
        _updatingSpace=true;
        try {
            var area=DesktopLayout.WorkAreaForWindow(this);
            MaxHeight=Math.Max(260,area.Height-16);
            var available = SizeToContent == SizeToContent.Manual ? Math.Min(Height, MaxHeight) : MaxHeight;
            ContentLayer.MaxHeight=double.PositiveInfinity;
            var bodyHeight = Math.Max(120, available - ToolbarHeader.ActualHeight - 46);
            SettingsScroll.MaxHeight=Math.Max(60, bodyHeight - 116);
            QuickScroll.MaxHeight=Math.Max(80,Math.Min(420,available*0.40));
            TaskListScroll.MaxHeight=Math.Max(60,bodyHeight-(_quickOpen?Math.Min(QuickPanel.ActualHeight,QuickScroll.MaxHeight+25):0)-(_shortcutsOpen?ShortcutsPanel.ActualHeight:0));
        } finally { _updatingSpace=false; }
    }
    private void Group_Expanded(object sender,RoutedEventArgs e)=>Dispatcher.BeginInvoke(UpdateAvailableSpace,DispatcherPriority.Loaded);
}

