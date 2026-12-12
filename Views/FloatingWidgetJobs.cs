using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DeskTodoWidget.JobKernel;
using DeskTodoWidget.Services;
using Button = System.Windows.Controls.Button;
using Forms = System.Windows.Forms;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private bool _personalOpen;
    private bool _inWindowJobsOpen;
    private bool _idleIntakeOpen;
    private IReadOnlyList<ExceptionRow> _displayedExceptions = [];

    private void RefreshJobSurface()
    {
        if (CalendarEnabled || string.Equals(_runtime.State.Settings.WorkspaceMode, "personal", StringComparison.OrdinalIgnoreCase))
        {
            _displayedExceptions = [];
            ExceptionList.Children.Clear();
            InWindowJobList.Children.Clear();
            IntakeList.Children.Clear();
            ApplyPersonalSlotVisibility(0, 0, 0);
            return;
        }
        var today = DateTime.Today;
        var strip = ExceptionStripCalculator.Build(_runtime.State.Jobs, _runtime.State.Events, _runtime.State.Intake, today);
        var cleanJobs = strip.CleanJobs;

        ExceptionSummary.Text = strip.Summary;
        // Exception rows are immutable and the buttons resolve jobs by ID when invoked.
        if (!_displayedExceptions.SequenceEqual(strip.Rows))
        {
            ExceptionList.Children.Clear();
            foreach (var row in strip.Rows) ExceptionList.Children.Add(CreateExceptionRow(row));
            _displayedExceptions = strip.Rows;
        }

        InWindowJobList.Children.Clear();
        if (cleanJobs.Count == 0)
        {
            _inWindowJobsOpen = false;
        }
        else if (_inWindowJobsOpen)
        {
            foreach (var job in cleanJobs)
            {
                InWindowJobList.Children.Add(CreateCleanJobRow(job));
            }
        }
        InWindowJobsButton.Content = _inWindowJobsOpen
            ? "收起在窗单"
            : $"在窗正常 · {cleanJobs.Count} 单";

        IntakeList.Children.Clear();
        foreach (var item in _runtime.State.Intake.Where(item => item.Disposition is IntakeDisposition.PendingConfirmation or IntakeDisposition.Unrecognized))
        {
            IntakeList.Children.Add(CreateIntakeRow(item));
        }

        var openTodos = _runtime.State.Tasks.Count(task => !task.IsDeleted && !task.IsCompleted);
        PersonalSlotButton.Content = _personalOpen ? "收起个人侧槽" : $"个人侧槽 · {openTodos} 项未完成";
        ApplyPersonalSlotVisibility(cleanJobs.Count, strip.ConflictCount, strip.UnconfirmedDue);
    }

    private void ApplyPersonalSlotVisibility(int cleanJobCount, int conflicts, int unconfirmedDue)
    {
        var workspaceMode = _runtime.State.Settings.WorkspaceMode;
        if (!CalendarEnabled && string.Equals(workspaceMode, "personal", StringComparison.OrdinalIgnoreCase))
        {
            IntakeSlot.Visibility = Visibility.Collapsed;
            ExceptionStrip.Visibility = Visibility.Collapsed;
            PersonalSlotButton.Visibility = Visibility.Collapsed;
            InWindowJobsButton.Visibility = Visibility.Collapsed;
            InWindowJobList.Visibility = Visibility.Collapsed;
            TaskPanel.Visibility = Visibility.Visible;
            if (_widgetSearch.Length > 0) WidgetSearchPanel.Visibility = Visibility.Visible;
            FilterExpander.Visibility = Visibility.Visible;
            WidgetSummaryCard.Visibility = _runtime.State.Settings.WidgetSummaryVisible ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        var hasJobs = cleanJobCount > 0 || conflicts > 0 || unconfirmedDue > 0;
        var morning = !CalendarEnabled && (hasJobs || IntakeList.Children.Count > 0 || workspaceMode == "jobs");
        var showTodos = CalendarEnabled || !morning || _personalOpen;
        IntakeSlot.Visibility = CalendarEnabled ? Visibility.Collapsed : Visibility.Visible;
        if (morning) _idleIntakeOpen = false;
        IdleIntakeToggle.Visibility = morning ? Visibility.Collapsed : Visibility.Visible;
        IdleIntakeToggle.Content = _idleIntakeOpen ? "收起进件槽" : "作业进件…";
        IntakeBody.Visibility = morning || _idleIntakeOpen ? Visibility.Visible : Visibility.Collapsed;
        ExceptionStrip.Visibility = !CalendarEnabled && hasJobs ? Visibility.Visible : Visibility.Collapsed;
        PersonalSlotButton.Visibility = morning ? Visibility.Visible : Visibility.Collapsed;
        InWindowJobsButton.Visibility = morning && cleanJobCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        InWindowJobList.Visibility = morning && cleanJobCount > 0 && _inWindowJobsOpen ? Visibility.Visible : Visibility.Collapsed;
        if (!showTodos)
        {
            FilterExpander.Visibility = Visibility.Collapsed;
            WidgetSummaryCard.Visibility = Visibility.Collapsed;
            WidgetSearchPanel.Visibility = Visibility.Collapsed;
            TaskPanel.Visibility = Visibility.Collapsed;
            DayActionsPanel.Visibility = Visibility.Collapsed;
            EmptyState.Visibility = Visibility.Collapsed;
            MoreTasksButton.Visibility = Visibility.Collapsed;
            return;
        }

        TaskPanel.Visibility = Visibility.Visible;
        if (_widgetSearch.Length > 0) WidgetSearchPanel.Visibility = Visibility.Visible;
        if (!CalendarEnabled)
        {
            FilterExpander.Visibility = Visibility.Visible;
            WidgetSummaryCard.Visibility = _runtime.State.Settings.WidgetSummaryVisible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ToggleIdleIntake_Click(object sender, RoutedEventArgs e)
    {
        _idleIntakeOpen = !_idleIntakeOpen;
        RefreshJobSurface();
        e.Handled = true;
    }

    private void TogglePersonalSlot_Click(object sender, RoutedEventArgs e)
    {
        _personalOpen = !_personalOpen;
        RefreshTasks();
        RefreshJobSurface();
        e.Handled = true;
    }

    private void ToggleInWindowJobs_Click(object sender, RoutedEventArgs e)
    {
        _inWindowJobsOpen = !_inWindowJobsOpen;
        RefreshJobSurface();
        e.Handled = true;
    }

    private void ExportJobLedger_Click(object sender, RoutedEventArgs e)
    {
        _runtime.ExportJobLedger(this);
        e.Handled = true;
    }

    private void PasteJob_Click(object sender, RoutedEventArgs e)
    {
        string? text = null;
        try
        {
            if (Clipboard.ContainsText()) text = Clipboard.GetText();
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException) { }

        if (string.IsNullOrWhiteSpace(text))
        {
            text = IntakeConfirmWindow.PromptPasteText(this);
            if (text is null)
            {
                e.Handled = true;
                return;
            }
        }
        _runtime.IngestJobText(text, "剪贴板");
        e.Handled = true;
    }

    private void ImportJob_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入作业条、表格或压缩包",
            Filter = "作业条、表格与压缩包 (*.txt;*.csv;*.tsv;*.zip)|*.txt;*.csv;*.tsv;*.zip|所有文件 (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            _runtime.IngestJobPaths(dialog.FileNames);
        }
        e.Handled = true;
    }

    private bool IsIntakeDrop(DragEventArgs e)
    {
        if (IntakeSlot.Visibility != Visibility.Visible || IntakeSlot.ActualWidth <= 0 || IntakeSlot.ActualHeight <= 0)
        {
            return false;
        }

        var point = e.GetPosition(IntakeSlot);
        return point.X >= 0 && point.Y >= 0 && point.X <= IntakeSlot.ActualWidth && point.Y <= IntakeSlot.ActualHeight;
    }

    private UIElement CreateIntakeRow(IntakeItem item)
    {
        var pending = item.Disposition == IntakeDisposition.PendingConfirmation;
        var title = pending
            ? "待确认 · " + (item.Draft is null ? System.IO.Path.GetFileName(item.Origin) : JobText.Label(item.Draft.ToJob(item.Origin, item.ReceivedAt)))
            : "待识别 · " + System.IO.Path.GetFileName(item.Origin);
        var detail = pending ? "确认后才成为作业单。驳回不会写入个人待办。" : item.FailureReason;
        var stack = new StackPanel();
        stack.Children.Add(Body(title, true));
        if (!string.IsNullOrWhiteSpace(detail)) stack.Children.Add(Body(detail, false));
        if (!pending && item.Excerpt.Length > 0) stack.Children.Add(Body("摘录：" + item.Excerpt, false));
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        if (pending)
        {
            var confirm = ActionButton("确认", "确认进件");
            confirm.Click += (_, _) => _runtime.ConfirmIntake(item.Id);
            actions.Children.Add(confirm);

            var supplement = ActionButton("补全确认…", "补全确认进件");
            supplement.Click += (_, _) =>
            {
                var dialog = new IntakeConfirmWindow(item) { Owner = this };
                if (dialog.ShowDialog() == true && dialog.Result is not null)
                {
                    _runtime.ConfirmIntake(item.Id, dialog.Result);
                }
            };
            actions.Children.Add(supplement);
        }
        else
        {
            var correct = ActionButton("修正并重新解析…", "修正待识别进件");
            correct.Click += (_, _) => _runtime.CorrectIntake(this, item);
            actions.Children.Add(correct);
        }
        var rejectName = pending ? "驳回待确认" : "驳回待识别";
        var reject = ActionButton("驳回", rejectName);
        reject.Click += (_, _) => _runtime.RejectIntake(item.Id);
        actions.Children.Add(reject);
        stack.Children.Add(actions);
        return Card(stack, pending ? 1 : 3);
    }

    private UIElement CreateExceptionRow(ExceptionRow row)
    {
        var stack = new StackPanel();
        stack.Children.Add(Body(row.Title, true));
        stack.Children.Add(Body(row.Reason, false));
        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        if (row.Action != JobActionKind.None)
        {
            var label = row.Action == JobActionKind.AttachEvidence ? "记下交付证据或书面弃权" : row.ActionLabel;
            var button = ActionButton(label, label);
            button.Click += (_, _) => RunJobAction(row.JobId, row.Action);
            actions.Children.Add(button);
        }
        var details = ActionButton("详情 ↗", "打开异常单详情");
        details.Click += (_, _) => _runtime.ShowJobDetails(row.JobId);
        actions.Children.Add(details);
        stack.Children.Add(actions);
        return Card(stack, 3);
    }

    private UIElement CreateCleanJobRow(Job job)
    {
        var stack = new StackPanel();
        stack.Children.Add(Body(JobText.Label(job), true));
        var windowLine = $"窗口：{JobText.FormatDay(job.WindowStart)} ~ {JobText.FormatDay(job.WindowEnd)}";
        if (!string.IsNullOrWhiteSpace(job.Project)) windowLine += "  ·  " + job.Project;
        stack.Children.Add(Body(windowLine, false));
        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        var land = ActionButton("交付落地…", "在窗单交付落地");
        land.Click += (_, _) => AskEvidenceOrWaiver(job.Id);
        var details = ActionButton("详情 / 试算 ↗", "打开在窗单详情");
        details.Click += (_, _) => _runtime.ShowJobDetails(job.Id);
        actions.Children.Add(land);
        actions.Children.Add(details);
        stack.Children.Add(actions);
        return Card(stack, 1);
    }

    private void RunJobAction(Guid jobId, JobActionKind kind)
    {
        try
        {
            switch (kind)
            {
                case JobActionKind.ChaseCopy:
                    Copy(_runtime.ApplyJobAction(jobId, kind, null, null), "催稿草稿已复制到剪贴板。");
                    break;
                case JobActionKind.ProbeCollision:
                    Copy(_runtime.ApplyJobAction(jobId, kind, null, null), "会撞上的窗口已复制到剪贴板。");
                    break;
                case JobActionKind.DeliveryCheck:
                case JobActionKind.WriteTicket:
                    var folder = PickFolder(kind == JobActionKind.DeliveryCheck ? "选择要核对的文件夹" : "选择写出作业条的文件夹");
                    if (folder is null) return;
                    _runtime.ApplyJobAction(jobId, kind, folder, null);
                    _runtime.Announce(kind == JobActionKind.DeliveryCheck
                        ? "已写交付核对，并记入事件。还不能标为落地。"
                        : "已写出作业条，并记入事件。还不能标为落地。");
                    break;
                case JobActionKind.AttachEvidence:
                case JobActionKind.RecordWaiver:
                    AskEvidenceOrWaiver(jobId);
                    break;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ThemedMessageBox.Show(this, exception.Message, "动作没有执行");
        }
    }

    private void Copy(string text, string success)
    {
        try
        {
            Clipboard.SetText(text);
            _runtime.Announce(success);
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException)
        {
            _runtime.Announce("动作已记入事件。剪贴板现在不可用。");
        }
    }

    private string? PickFolder(string description)
    {
        using var dialog = new Forms.FolderBrowserDialog { Description = description, UseDescriptionForTitle = true };
        return dialog.ShowDialog() == Forms.DialogResult.OK ? dialog.SelectedPath : null;
    }

    private void AskEvidenceOrWaiver(Guid jobId)
    {
        var dialog = new Window
        {
            Title = "落地",
            Width = 440,
            Height = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        ThemedWindows.Prepare(dialog);
        dialog.SetResourceReference(Window.BackgroundProperty, "SurfaceStrongBrush");
        dialog.SetResourceReference(Window.ForegroundProperty, "TextBrush");
        var explanation = Body("没有交付证据或书面弃权，不能标为落地。选择证据文件，或在下方填写书面弃权原因：", true);
        var note = new TextBox { MinHeight = 76, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
        note.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        note.SetResourceReference(Control.BackgroundProperty, "SurfaceSoftBrush");
        string? evidence = null;
        var pick = ActionButton("选择证据文件", "选择证据文件");
        pick.Click += (_, _) =>
        {
            var file = new Microsoft.Win32.OpenFileDialog { Title = "交付证据", CheckFileExists = true };
            if (file.ShowDialog(dialog) == true)
            {
                evidence = file.FileName;
                pick.Content = System.IO.Path.GetFileName(evidence);
            }
        };
        var ok = ActionButton("记入事件", "记入落地事件");
        ok.Click += (_, _) =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(evidence))
                {
                    _runtime.ApplyJobAction(jobId, JobActionKind.AttachEvidence, evidence, null);
                    _runtime.Announce("已记下交付证据。这一单标为落地。");
                    dialog.DialogResult = true;
                }
                else if (!string.IsNullOrWhiteSpace(note.Text))
                {
                    _runtime.ApplyJobAction(jobId, JobActionKind.RecordWaiver, null, note.Text);
                    _runtime.Announce("已记下书面弃权。这一单标为落地。");
                    dialog.DialogResult = true;
                }
                else
                {
                    ThemedMessageBox.Show(dialog, "要选一个证据文件，或写明弃权原因。不能直接标成完成。", "还不能落地");
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                ThemedMessageBox.Show(dialog, exception.Message, "动作没有执行");
            }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(pick);
        buttons.Children.Add(ok);
        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(explanation);
        root.Children.Add(note);
        root.Children.Add(buttons);
        dialog.Content = root;
        dialog.ShowDialog();
    }

    private static TextBlock Body(string text, bool strong)
    {
        var block = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontSize = strong ? 12 : 11,
            FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(0, 2, 0, 0)
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, strong ? "TextBrush" : "MutedTextBrush");
        block.SetResourceReference(TextBlock.FontFamilyProperty, "MenuFontFamily");
        return block;
    }

    private Button ActionButton(string label, string automationName)
    {
        var button = new Button
        {
            Content = label,
            Style = (Style)FindResource("PanelButton"),
            Margin = new Thickness(0, 6, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(button, automationName);
        return button;
    }

    private Border Card(UIElement child, int leftBorder)
    {
        var border = new Border
        {
            Child = child,
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(8, 6, 8, 6),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(leftBorder, 1, 1, 1)
        };
        border.SetResourceReference(Border.BackgroundProperty, "WidgetFieldBrush");
        border.SetResourceReference(Border.BorderBrushProperty, leftBorder > 1 ? "AccentBrush" : "WidgetBorderBrush");
        return border;
    }
}
