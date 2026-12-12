using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DeskTodoWidget.JobKernel;
using DeskTodoWidget.Services;
using Button = System.Windows.Controls.Button;
using Forms = System.Windows.Forms;

namespace DeskTodoWidget.Views;

public partial class MainWindow
{
    private string _jobFilter = "attention";
    private string _jobSearch = "";
    private TextBlock? _jobMorningBanner;
    private TextBlock? _jobStatsSubtitle;
    private StackPanel? _jobCardList;
    private TextBox? _jobSearchBox;
    private readonly Dictionary<string, Button> _jobFilterButtons = [];
    private IReadOnlyList<JobLedgerRow> _ledger = [];
    private List<IntakeItem> _pendingIntake = [];
    private readonly Dictionary<JobLedgerRow, UIElement> _jobCards = new(ReferenceEqualityComparer.Instance);

    private void InitializeJobWorkbench()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var pills = new WrapPanel();
        foreach (var (key, label) in new[]
        {
            ("attention", "需处理异常"),
            ("clean", "在窗与待进窗"),
            ("intake", "进件队列"),
            ("landed", "已落地归档"),
            ("all", "全部作业单")
        })
        {
            var btn = new Button
            {
                Content = label,
                Tag = key,
                Style = (Style)FindResource("NavigationPill")
            };
            AutomationProperties.SetName(btn, "筛选作业：" + label);
            btn.Click += (_, _) => { _jobFilter = key; RenderJobCards(); };
            _jobFilterButtons[key] = btn;
            pills.Children.Add(btn);
        }
        root.Children.Add(pills);

        var header = new DockPanel { Margin = new Thickness(0, 8, 0, 10) };
        var toolbar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(toolbar, Dock.Right);

        var pasteBtn = new Button { Content = "粘贴进件", Margin = new Thickness(0, 0, 6, 0), Style = (Style)FindResource("GhostButton") };
        AutomationProperties.SetName(pasteBtn, "工作台粘贴进件");
        pasteBtn.Click += (_, _) => PasteJobFromWorkbench();

        var importBtn = new Button { Content = "导入作业条…", Margin = new Thickness(0, 0, 6, 0), Style = (Style)FindResource("GhostButton") };
        AutomationProperties.SetName(importBtn, "工作台导入作业");
        importBtn.Click += (_, _) => ImportJobFromWorkbench();

        var exportBtn = new Button { Content = "导出台账…", Style = (Style)FindResource("GhostButton") };
        AutomationProperties.SetName(exportBtn, "工作台导出台账");
        exportBtn.Click += (_, _) => _runtime.ExportJobLedger(this);

        toolbar.Children.Add(pasteBtn);
        toolbar.Children.Add(importBtn);
        toolbar.Children.Add(exportBtn);
        header.Children.Add(toolbar);

        var summaryStack = new StackPanel();
        _jobMorningBanner = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        _jobStatsSubtitle = new TextBlock { FontSize = 11.5, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        _jobStatsSubtitle.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        summaryStack.Children.Add(_jobMorningBanner);
        summaryStack.Children.Add(_jobStatsSubtitle);
        header.Children.Add(summaryStack);
        Grid.SetRow(header, 1);
        root.Children.Add(header);

        var searchRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        _jobSearchBox = new TextBox { ToolTip = "搜索客户、项目、语对、文件名或事件摘要" };
        AutomationProperties.SetName(_jobSearchBox, "搜索作业单");
        var watermark = new TextBlock
        {
            Text = "搜索客户、项目、语对、待补文件或事件记录…",
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        watermark.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        _jobSearchBox.TextChanged += (_, _) =>
        {
            var query = _jobSearchBox.Text.Trim();
            if (_jobSearch == query) return;
            _jobSearch = query;
            watermark.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            RenderJobCards();
        };
        searchRow.Children.Add(_jobSearchBox);
        searchRow.Children.Add(watermark);
        Grid.SetRow(searchRow, 2);
        root.Children.Add(searchRow);

        var cardContainer = new Border { Style = (Style)FindResource("GlassCardStrong"), Padding = new Thickness(10) };
        _jobCardList = new StackPanel();
        cardContainer.Child = new ScrollViewer
        {
            Content = _jobCardList,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(cardContainer, 3);
        root.Children.Add(cardContainer);

        JobWorkbenchHost.Content = root;
    }

    private void RefreshJobWorkbench()
    {
        if (_jobMorningBanner is null || _jobStatsSubtitle is null || _jobCardList is null) return;
        var state = _runtime.State;
        _ledger = JobLedger.Build(state.Jobs, state.Events, state.Intake, DateTime.Today, out var strip);
        _pendingIntake = state.Intake.Where(i => i.Disposition is IntakeDisposition.PendingConfirmation or IntakeDisposition.Unrecognized).ToList();
        var landedCount = _ledger.Count(r => r.Stage is JobStage.LandedEvidence or JobStage.LandedWaiver);
        var cleanCount = _ledger.Count(r => r.Stage is JobStage.InWindow or JobStage.Upcoming);

        _jobMorningBanner.Text = strip.Summary;
        _jobStatsSubtitle.Text = $"需处理 {strip.ConflictCount} 单  ·  在窗及待进窗 {cleanCount} 单  ·  待确认/待识别进件 {_pendingIntake.Count} 条  ·  已落地归档 {landedCount} 单  ·  只追加事件 {state.Events.Count} 条";
        _jobCards.Clear();
        RenderJobCards();
    }

    // Search and filter changes only narrow the current projection. A workspace change,
    // day rollover or return to the tab replaces the projection and its click handlers.
    private void RenderJobCards()
    {
        if (_jobCardList is null) return;
        foreach (var (key, button) in _jobFilterButtons)
            SetViewButtonState(button, _jobFilter == key);
        if (_jobFilter == "intake")
        {
            _jobCardList.Children.Clear();
            RenderIntakeCards(_pendingIntake);
            return;
        }

        var filtered = _ledger.Where(row => _jobFilter switch
        {
            "attention" => row.Stage == JobStage.Attention,
            "clean" => row.Stage is JobStage.InWindow or JobStage.Upcoming,
            "landed" => row.Stage is JobStage.LandedEvidence or JobStage.LandedWaiver,
            _ => true
        }).Where(MatchesJobSearch).ToList();

        if (filtered.Count == 0)
        {
            _jobCardList.Children.Clear();
            var empty = new TextBlock
            {
                Text = _jobSearch.Length > 0 ? "当前筛选范围内没有匹配的作业单。" : _jobFilter switch
                {
                    "attention" => "当前没有偏离窗口、缺文件或重叠冲突的作业单。",
                    "clean" => "当前没有在窗或待进窗的无冲突作业单。",
                    "landed" => "尚无附带交付证据或书面弃权的已落地作业单。",
                    _ => "当前没有匹配的作业单。可点击右上角「粘贴进件」或「导入作业条…」。"
                },
                FontSize = 12.5,
                Margin = new Thickness(6, 12, 6, 12)
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            _jobCardList.Children.Add(empty);
            return;
        }

        var cards = new List<UIElement>(filtered.Count);
        foreach (var row in filtered)
        {
            if (!_jobCards.TryGetValue(row, out var card))
                _jobCards[row] = card = CreateWorkbenchJobCard(row);
            cards.Add(card);
        }
        if (_jobCardList.Children.Cast<UIElement>().SequenceEqual(cards)) return;
        _jobCardList.Children.Clear();
        foreach (var card in cards) _jobCardList.Children.Add(card);
    }

    private void RenderIntakeCards(List<IntakeItem> activeIntake)
    {
        if (_jobCardList is null) return;
        var items = activeIntake.Where(item =>
            string.IsNullOrWhiteSpace(_jobSearch)
            || item.Origin.Contains(_jobSearch, StringComparison.CurrentCultureIgnoreCase)
            || item.Excerpt.Contains(_jobSearch, StringComparison.CurrentCultureIgnoreCase)
            || item.FailureReason.Contains(_jobSearch, StringComparison.CurrentCultureIgnoreCase)
            || (item.Draft is { } d && (d.Client.Contains(_jobSearch, StringComparison.CurrentCultureIgnoreCase) || d.Project.Contains(_jobSearch, StringComparison.CurrentCultureIgnoreCase))))
            .OrderByDescending(i => i.ReceivedAt)
            .ToList();

        if (items.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = _jobSearch.Length > 0 ? "没有匹配的进件。" : "进件队列为空。解析成功的进件在此等待确认；解析失败的留作待识别，绝不混入个人待办。",
                FontSize = 12.5,
                Margin = new Thickness(6, 12, 6, 12)
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            _jobCardList.Children.Add(empty);
            return;
        }

        foreach (var item in items)
        {
            var pending = item.Disposition == IntakeDisposition.PendingConfirmation;
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(pending ? 2 : 3, 1, 1, 1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            card.SetResourceReference(Border.BackgroundProperty, "SurfaceStrongBrush");
            card.SetResourceReference(Border.BorderBrushProperty, pending ? "AccentBrush" : "BorderBrush");

            var stack = new StackPanel();
            var title = pending
                ? "待确认 · " + (item.Draft is null ? Path.GetFileName(item.Origin) : JobText.Label(item.Draft.ToJob(item.Origin, item.ReceivedAt)))
                : "待识别 · " + Path.GetFileName(item.Origin);
            stack.Children.Add(new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });

            var sub = new TextBlock
            {
                Text = pending ? $"来源：{item.Origin}  ·  进件于 {item.ReceivedAt:yyyy-MM-dd HH:mm}" : $"{item.FailureReason}（来源：{item.Origin}）",
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 6)
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            stack.Children.Add(sub);
            if (!pending && item.Excerpt.Length > 0)
                stack.Children.Add(new TextBlock { Text = "摘录：" + item.Excerpt, TextWrapping = TextWrapping.Wrap });

            var actions = new WrapPanel();
            if (pending)
            {
                var confirmBtn = new Button { Content = "确认", Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 5, 10, 5) };
                confirmBtn.Click += (_, _) => _runtime.ConfirmIntake(item.Id);
                actions.Children.Add(confirmBtn);

                var editBtn = new Button { Content = "补全确认…", Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 5, 10, 5), Style = (Style)FindResource("GhostButton") };
                editBtn.Click += (_, _) =>
                {
                    var dialog = new IntakeConfirmWindow(item) { Owner = this };
                    if (dialog.ShowDialog() == true && dialog.Result is not null)
                        _runtime.ConfirmIntake(item.Id, dialog.Result);
                };
                actions.Children.Add(editBtn);
            }
            else
            {
                var correct = new Button { Content = "修正并重新解析…", Margin = new Thickness(0, 0, 6, 0) };
                correct.Click += (_, _) => _runtime.CorrectIntake(this, item);
                actions.Children.Add(correct);
            }

            var rejectBtn = new Button { Content = "驳回", Padding = new Thickness(10, 5, 10, 5), Style = (Style)FindResource("GhostButton") };
            rejectBtn.Click += (_, _) => _runtime.RejectIntake(item.Id);
            actions.Children.Add(rejectBtn);

            stack.Children.Add(actions);
            card.Child = stack;
            _jobCardList.Children.Add(card);
        }
    }

    private UIElement CreateWorkbenchJobCard(JobLedgerRow row)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(row.Stage == JobStage.Attention ? 3 : 1, 1, 1, 1),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 8)
        };
        card.SetResourceReference(Border.BackgroundProperty, "SurfaceStrongBrush");
        card.SetResourceReference(Border.BorderBrushProperty, row.Stage == JobStage.Attention ? "AccentBrush" : "BorderBrush");

        var stack = new StackPanel();
        var titleBlock = new TextBlock
        {
            Text = $"[{row.StageLabel}]  {JobText.Label(row.Job)}",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        stack.Children.Add(titleBlock);

        var detailParts = new List<string>
        {
            $"窗口：{JobText.FormatDay(row.Job.WindowStart)} ~ {JobText.FormatDay(row.Job.WindowEnd)}"
        };
        if (!string.IsNullOrWhiteSpace(row.Job.Project)) detailParts.Add("项目：" + row.Job.Project);
        if (!string.IsNullOrWhiteSpace(row.AttentionReason)) detailParts.Add("异常：" + row.AttentionReason);
        if (!string.IsNullOrWhiteSpace(row.LandingProof)) detailParts.Add("落地：" + row.LandingProof);
        detailParts.Add($"事件 {row.EventCount} 条（最近：{row.LastEventSummary}）");

        var detailBlock = new TextBlock
        {
            Text = string.Join("  ·  ", detailParts),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 8)
        };
        detailBlock.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        stack.Children.Add(detailBlock);

        var actions = new WrapPanel();
        if (row.Stage is not (JobStage.LandedEvidence or JobStage.LandedWaiver) && row.RecommendedAction != JobActionKind.None)
        {
            var primaryLabel = row.RecommendedAction == JobActionKind.AttachEvidence ? "交付证据落地…" : row.RecommendedActionLabel;
            var primaryBtn = new Button { Content = primaryLabel, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 5, 10, 5) };
            primaryBtn.Click += (_, _) => ExecuteWorkbenchAction(row.Job.Id, row.RecommendedAction);
            actions.Children.Add(primaryBtn);
        }

        var detailsBtn = new Button
        {
            Content = "详情 / 改期试算 / 事件流 ↗",
            Padding = new Thickness(10, 5, 10, 5),
            Style = (Style)FindResource("GhostButton")
        };
        AutomationProperties.SetName(detailsBtn, "打开工作台作业详情");
        detailsBtn.Click += (_, _) => _runtime.ShowJobDetails(row.Job.Id);
        actions.Children.Add(detailsBtn);

        stack.Children.Add(actions);
        card.Child = stack;
        return card;
    }

    private bool MatchesJobSearch(JobLedgerRow row)
    {
        if (string.IsNullOrWhiteSpace(_jobSearch)) return true;
        var q = _jobSearch;
        return row.Job.Client.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || row.Job.Project.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || row.Job.Source.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || row.Job.LanguagePair.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || row.Job.VolumeText.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || row.StageLabel.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || row.AttentionReason.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || row.LastEventSummary.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || row.LandingProof.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || row.EffectiveMissing.Any(f => f.Contains(q, StringComparison.CurrentCultureIgnoreCase))
               || row.EffectiveReceived.Any(f => f.Contains(q, StringComparison.CurrentCultureIgnoreCase));
    }

    private void PasteJobFromWorkbench()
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
            if (text is null) return;
        }
        _jobFilter = "intake";
        _runtime.IngestJobText(text, "剪贴板");
    }

    private void ImportJobFromWorkbench()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入作业条、表格或压缩包",
            Filter = "作业条、表格与压缩包 (*.txt;*.csv;*.tsv;*.zip)|*.txt;*.csv;*.tsv;*.zip|所有文件 (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        _jobFilter = "intake";
        _runtime.IngestJobPaths(dialog.FileNames);
    }

    private void ExecuteWorkbenchAction(Guid jobId, JobActionKind kind)
    {
        try
        {
            switch (kind)
            {
                case JobActionKind.ChaseCopy:
                case JobActionKind.ProbeCollision:
                    var text = _runtime.ApplyJobAction(jobId, kind, null, null);
                    try { Clipboard.SetText(text); _runtime.Announce("已复制到剪贴板，并记入事件。"); }
                    catch (Exception ex) when (ex is ExternalException or InvalidOperationException) { _runtime.Announce("已记入事件。当前剪贴板不可用。"); }
                    break;
                case JobActionKind.DeliveryCheck:
                case JobActionKind.WriteTicket:
                    using (var picker = new Forms.FolderBrowserDialog
                    {
                        Description = kind == JobActionKind.DeliveryCheck ? "选择要核对的文件夹" : "选择写出作业条的文件夹",
                        UseDescriptionForTitle = true
                    })
                    {
                        if (picker.ShowDialog() != Forms.DialogResult.OK) return;
                        _runtime.ApplyJobAction(jobId, kind, picker.SelectedPath, null);
                        _runtime.Announce(kind == JobActionKind.DeliveryCheck ? "已写交付核对，并记入事件。" : "已写出作业条，并记入事件。");
                    }
                    break;
                case JobActionKind.AttachEvidence:
                case JobActionKind.RecordWaiver:
                    _runtime.ShowJobDetails(jobId);
                    break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ThemedMessageBox.Show(this, ex.Message, "动作没有执行");
        }
    }
}
