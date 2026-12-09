using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using DeskTodoWidget.JobKernel;
using DeskTodoWidget.Services;
using Button = System.Windows.Controls.Button;
using Forms = System.Windows.Forms;

namespace DeskTodoWidget.Views;

public sealed class JobDetailsWindow : Window
{
    private readonly AppRuntime _runtime;
    private readonly Job _job;
    private readonly StackPanel _body = new() { Margin = new Thickness(20) };
    private readonly DatePicker _probeStart = new() { MinHeight = 36, ToolTip = "拟改期起期" };
    private readonly DatePicker _probeEnd = new() { MinHeight = 36, ToolTip = "拟改期止期" };
    private readonly TextBlock _probePreview = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly TextBox _waiverInput = new() { MinHeight = 60, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8), ToolTip = "填写书面弃权原因（如客户邮件确认取消）" };
    private bool _refreshing;

    public JobDetailsWindow(AppRuntime runtime, Job job)
    {
        ThemedWindows.Prepare(this);
        WorkspaceSearchWindow.Bind(this, runtime);
        _runtime = runtime;
        _job = job;
        Title = "作业单详情与只追加事件";
        Width = 540;
        Height = 680;
        MinWidth = 400;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        SetResourceReference(BackgroundProperty, "AppBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");

        _probeStart.SetResourceReference(Control.ForegroundProperty, "DateTextBrush");
        _probeStart.SetResourceReference(Control.BackgroundProperty, "DateSurfaceBrush");
        _probeStart.DateValidationError += (_, e) => e.ThrowException = false;
        _probeEnd.SetResourceReference(Control.ForegroundProperty, "DateTextBrush");
        _probeEnd.SetResourceReference(Control.BackgroundProperty, "DateSurfaceBrush");
        _probeEnd.DateValidationError += (_, e) => e.ThrowException = false;
        _probePreview.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        _waiverInput.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _waiverInput.SetResourceReference(Control.BackgroundProperty, "SurfaceStrongBrush");

        _probeStart.SelectedDate = job.WindowStart;
        _probeEnd.SelectedDate = job.WindowEnd;
        _probeStart.SelectedDateChanged += (_, _) => UpdateProbePreview();
        _probeEnd.SelectedDateChanged += (_, _) => UpdateProbePreview();

        Content = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Loaded += (_, _) => { DesktopLayout.FitDialog(this); Refresh(); };
        runtime.StateChanged += RuntimeChanged;
        Closed += (_, _) => runtime.StateChanged -= RuntimeChanged;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void RuntimeChanged(object? sender, EventArgs e) => Refresh();

    private static TextBlock Text(string value, double size = 13, bool muted = false, bool bold = false)
    {
        var block = new TextBlock
        {
            Text = value,
            FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, muted ? "MutedTextBrush" : "TextBrush");
        return block;
    }

    private static void ReleaseFromParent(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel:
                panel.Children.Remove(element);
                break;
            case Decorator decorator when ReferenceEquals(decorator.Child, element):
                decorator.Child = null;
                break;
            case ContentControl content when ReferenceEquals(content.Content, element):
                content.Content = null;
                break;
        }
    }

    private static Button MakeButton(string label, string automationName, Action action, bool ghost = false)
    {
        var button = new Button
        {
            Content = label,
            MinHeight = 34,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = new Thickness(12, 6, 12, 6)
        };
        if (ghost) button.Style = (Style)Application.Current.FindResource("GhostButton");
        AutomationProperties.SetName(button, automationName);
        button.Click += (_, _) => action();
        return button;
    }

    private void Refresh()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            _body.Children.Clear();
            var ledgerRow = JobLedger.Build(_runtime.State.Jobs, _runtime.State.Events, DateTime.Today)
                .FirstOrDefault(row => row.Job.Id == _job.Id);
            var stageLabel = ledgerRow?.StageLabel ?? (JobPhase.IsLanded(_runtime.State.Events, _job.Id) ? "已落地" : "在途");

            _body.Children.Add(Text(JobText.Label(_job), 20, bold: true));
            var metaLine = $"当前阶段：{stageLabel}  ·  窗口：{JobText.FormatDay(_job.WindowStart)} ~ {JobText.FormatDay(_job.WindowEnd)}";
            if (!string.IsNullOrWhiteSpace(ledgerRow?.AttentionReason))
                metaLine += $"  ·  {ledgerRow.AttentionReason}";
            _body.Children.Add(Text(metaLine, 12, muted: true));

            var fields = new List<string>();
            if (!string.IsNullOrWhiteSpace(_job.Client)) fields.Add("客户：" + _job.Client);
            if (!string.IsNullOrWhiteSpace(_job.Project)) fields.Add("项目：" + _job.Project);
            if (!string.IsNullOrWhiteSpace(_job.Source)) fields.Add("来源：" + _job.Source);
            if (!string.IsNullOrWhiteSpace(_job.LanguagePair)) fields.Add("语对：" + _job.LanguagePair);
            if (!string.IsNullOrWhiteSpace(_job.VolumeText)) fields.Add("数量：" + _job.VolumeText);
            if (_job.FileCount is { } count) fields.Add($"文件数：{count}");
            if (fields.Count > 0) _body.Children.Add(Text(string.Join("    ", fields), 12.5));

            var effectiveMissing = JobPhase.EffectiveMissingFiles(_job, _runtime.State.Events);
            var effectiveReceived = JobPhase.EffectiveReceivedFiles(_job, _runtime.State.Events);
            var missingLine = effectiveMissing.Count == 0
                ? (_job.MissingFiles.Count > 0 ? $"待补文件：无（原缺 {string.Join("、", _job.MissingFiles)} 已通过交付核对核销）" : "待补文件：无")
                : "待补文件：" + string.Join("、", effectiveMissing);
            _body.Children.Add(Text(missingLine, 12.5));
            if (effectiveReceived.Count > 0)
                _body.Children.Add(Text("已收 / 已核文件：" + string.Join("、", effectiveReceived), 12, muted: true));
            if (!string.IsNullOrWhiteSpace(_job.Origin))
                _body.Children.Add(Text("进件来源路径：" + _job.Origin, 11.5, muted: true));

            if (JobPhase.LandingEvent(_runtime.State.Events, _job.Id) is { } landing)
            {
                var proof = landing.Kind == JobEventKind.EvidenceAttached
                    ? $"落地证据文件：{landing.EvidencePath}（{landing.At:yyyy-MM-dd HH:mm}）"
                    : $"书面弃权说明：{landing.WaiverNote}（{landing.At:yyyy-MM-dd HH:mm}）";
                _body.Children.Add(Text(proof, 12.5, bold: true));
            }

            _body.Children.Add(Text("动作包（只追加事件，不改写历史）", 15, bold: true));
            var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            actions.Children.Add(MakeButton("复制催稿草稿", "详情复制催稿草稿", () => RunCopyAction(JobActionKind.ChaseCopy, "催稿草稿已复制到剪贴板，并记入事件。"), ghost: true));
            actions.Children.Add(MakeButton("对照文件夹核对…", "详情对照文件夹核对", () => RunFolderAction(JobActionKind.DeliveryCheck, "选择要核对的交付或来件文件夹"), ghost: true));
            actions.Children.Add(MakeButton("写出作业条…", "详情写出作业条", () => RunFolderAction(JobActionKind.WriteTicket, "选择写出作业条.txt 的文件夹"), ghost: true));
            actions.Children.Add(MakeButton("复制当前重叠窗口", "详情复制重叠窗口", () => RunCopyAction(JobActionKind.ProbeCollision, "当前重叠窗口清单已复制到剪贴板，并记入事件。"), ghost: true));
            actions.Children.Add(MakeButton("选择交付证据落地…", "详情选择交付证据落地", AttachEvidenceFile));
            _body.Children.Add(actions);

            _body.Children.Add(Text("改期窗口碰撞试算（先试算，确认后再记入事件）", 15, bold: true));
            var probeGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            probeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            probeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            probeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ReleaseFromParent(_probeStart);
            ReleaseFromParent(_probeEnd);
            ReleaseFromParent(_probePreview);
            ReleaseFromParent(_waiverInput);
            var startGroup = new StackPanel();
            startGroup.Children.Add(Text("拟改期起", 11, muted: true));
            startGroup.Children.Add(_probeStart);
            var endGroup = new StackPanel();
            endGroup.Children.Add(Text("拟改期止", 11, muted: true));
            endGroup.Children.Add(_probeEnd);
            Grid.SetColumn(endGroup, 2);
            probeGrid.Children.Add(startGroup);
            probeGrid.Children.Add(endGroup);
            _body.Children.Add(probeGrid);
            UpdateProbePreview();
            _body.Children.Add(_probePreview);
            var probeButtons = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            probeButtons.Children.Add(MakeButton("复制试算结果并记入事件", "记录改期试算事件", RecordRescheduleProbe, ghost: true));
            _body.Children.Add(probeButtons);

            _body.Children.Add(Text("书面弃权落地（无交付文件时需写明书面依据）", 15, bold: true));
            _body.Children.Add(_waiverInput);
            _body.Children.Add(MakeButton("记入书面弃权并落地", "详情记入书面弃权", RecordWaiverNote, ghost: true));

            var jobEvents = _runtime.State.Events
                .Where(item => item is not null && item.JobId == _job.Id)
                .OrderByDescending(item => item.At)
                .ToList();
            _body.Children.Add(Text($"只追加事件流 · {jobEvents.Count} 条", 15, bold: true));
            if (jobEvents.Count == 0)
            {
                _body.Children.Add(Text("暂无事件记录。", 12, muted: true));
            }
            else
            {
                foreach (var evt in jobEvents)
                {
                    var card = new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(10, 8, 10, 8),
                        Margin = new Thickness(0, 0, 0, 8)
                    };
                    card.SetResourceReference(Border.BackgroundProperty, "SurfaceStrongBrush");
                    card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
                    var cardStack = new StackPanel();
                    cardStack.Children.Add(Text($"{evt.At:yyyy-MM-dd HH:mm:ss}  ·  {JobText.EventKindLabel(evt.Kind)}", 12, bold: true));
                    if (!string.IsNullOrWhiteSpace(evt.Detail))
                        cardStack.Children.Add(Text(evt.Detail.Trim(), 11.5, muted: true));
                    card.Child = cardStack;
                    _body.Children.Add(card);
                }
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void UpdateProbePreview()
    {
        if (_probeStart.SelectedDate is null && _probeEnd.SelectedDate is null)
        {
            _probePreview.Text = "选择拟改期起止日期，即可预览会与同组哪些在途作业单撞窗（预览本身不写盘）。";
            return;
        }
        var (_, report) = JobLedger.PreviewReschedule(_job, _probeStart.SelectedDate, _probeEnd.SelectedDate, _runtime.State.Jobs, _runtime.State.Events);
        _probePreview.Text = report.Trim();
    }

    private void RunCopyAction(JobActionKind kind, string notice)
    {
        try
        {
            var text = _runtime.ApplyJobAction(_job.Id, kind, null, null);
            TrySetClipboard(text, notice);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ThemedMessageBox.Show(this, ex.Message, "动作没有执行");
        }
    }

    private void RunFolderAction(JobActionKind kind, string prompt)
    {
        try
        {
            using var dialog = new Forms.FolderBrowserDialog { Description = prompt, UseDescriptionForTitle = true };
            if (dialog.ShowDialog() != Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dialog.SelectedPath)) return;
            _runtime.ApplyJobAction(_job.Id, kind, dialog.SelectedPath, null);
            _runtime.Announce(kind == JobActionKind.DeliveryCheck
                ? "已生成交付核对单并记入事件；已见到的缺件会自动投影核销。"
                : "已写出作业条文件并记入事件。");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ThemedMessageBox.Show(this, ex.Message, "动作没有执行");
        }
    }

    private void AttachEvidenceFile()
    {
        try
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "选择本机交付证据文件", CheckFileExists = true };
            if (picker.ShowDialog(this) != true) return;
            _runtime.ApplyJobAction(_job.Id, JobActionKind.AttachEvidence, picker.FileName, null);
            _runtime.Announce("已记下交付证据，这一单标为落地。");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ThemedMessageBox.Show(this, ex.Message, "动作没有执行");
        }
    }

    private void RecordRescheduleProbe()
    {
        try
        {
            var report = _runtime.ProbeJobReschedule(_job.Id, _probeStart.SelectedDate, _probeEnd.SelectedDate);
            TrySetClipboard(report, "改期试算结果已复制到剪贴板，并追加进事件流。");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ThemedMessageBox.Show(this, ex.Message, "试算未记录");
        }
    }

    private void RecordWaiverNote()
    {
        try
        {
            _runtime.ApplyJobAction(_job.Id, JobActionKind.RecordWaiver, null, _waiverInput.Text);
            _waiverInput.Clear();
            _runtime.Announce("已记下书面弃权，这一单标为落地。");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ThemedMessageBox.Show(this, ex.Message, "还不能落地");
        }
    }

    private void TrySetClipboard(string text, string successNotice)
    {
        try
        {
            Clipboard.SetText(text);
            _runtime.Announce(successNotice);
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            _runtime.Announce("动作已记入事件。当前剪贴板不可用。");
        }
    }
}
