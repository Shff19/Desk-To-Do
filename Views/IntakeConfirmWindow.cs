using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using DeskTodoWidget.JobKernel;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public sealed class IntakeConfirmWindow : Window
{
    private readonly TextBox _clientBox;
    private readonly TextBox _sourceBox;
    private readonly TextBox _projectBox;
    private readonly TextBox _pairBox;
    private readonly TextBox _volumeBox;
    private readonly TextBox _filesBox;
    private readonly DatePicker _startPicker;
    private readonly DatePicker _endPicker;
    private readonly TextBox _missingBox;
    private readonly TextBox _receivedBox;
    private readonly TextBlock _errorText;

    public JobDraft? Result { get; private set; }

    public IntakeConfirmWindow(IntakeItem item)
    {
        ThemedWindows.Prepare(this);
        var draft = (item.Draft ?? new JobDraft()).Clone();
        Title = "核对并补全进件";
        Width = 480;
        Height = 580;
        MinWidth = 380;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "AppBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");

        var panel = new StackPanel { Margin = new Thickness(20) };
        var subtitle = new TextBlock
        {
            Text = $"来源：{item.Origin}\n补全缺失要素后直接确认为作业单；取消不会改动原进件，也不会写入个人待办。",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        subtitle.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        panel.Children.Add(subtitle);

        _clientBox = FieldBox(draft.Client, "客户名称");
        _sourceBox = FieldBox(draft.Source, "来源渠道（如邮件、门户、文件夹）");
        _projectBox = FieldBox(draft.Project, "项目名称");
        _pairBox = FieldBox(draft.LanguagePair, "语对（如 en-US > zh-CN）");
        _volumeBox = FieldBox(draft.VolumeText, "数量或字数（如 3200字）");
        _filesBox = FieldBox(draft.FileCount?.ToString(CultureInfo.InvariantCulture) ?? "", "文件数（可选整数）");
        _startPicker = FieldDate(draft.WindowStart, "窗口起期");
        _endPicker = FieldDate(draft.WindowEnd, "窗口止期 / 交付截止日");
        _missingBox = FieldBox(string.Join("; ", draft.MissingFiles), "仍缺文件（以分号或顿号分隔）");
        _receivedBox = FieldBox(string.Join("; ", draft.ReceivedFiles), "已到文件（以分号或顿号分隔）");

        panel.Children.Add(TwoColumn("客户", _clientBox, "来源", _sourceBox));
        panel.Children.Add(TwoColumn("项目", _projectBox, "语对", _pairBox));
        panel.Children.Add(TwoColumn("数量 / 字数", _volumeBox, "文件数", _filesBox));
        panel.Children.Add(TwoColumn("窗口起", _startPicker, "窗口止 / 截止", _endPicker));
        panel.Children.Add(Labeled("缺文件（分号分隔）", _missingBox));
        panel.Children.Add(Labeled("已到文件（分号分隔）", _receivedBox));

        _errorText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 4, 0, 8)
        };
        _errorText.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
        panel.Children.Add(_errorText);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        var cancel = new Button { Content = "取消", MinWidth = 82, Margin = new Thickness(0, 0, 8, 0), Style = (Style)Application.Current.FindResource("GhostButton") };
        cancel.Click += (_, _) => DialogResult = false;
        var confirm = new Button { Content = "确认生成作业单", MinWidth = 128 };
        AutomationProperties.SetName(confirm, "保存补全并确认进件");
        confirm.Click += Confirm_Click;
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        panel.Children.Add(actions);

        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Loaded += (_, _) => DesktopLayout.FitDialog(this);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; } };
    }

    public static string? PromptPasteText(Window owner, IntakeItem? correction = null, Func<string, string?>? validate = null)
    {
        var window = new Window
        {
            Title = correction is null ? "粘贴作业条或表格进件" : "修正待识别进件",
            Width = 480,
            Height = 360,
            MinWidth = 360,
            MinHeight = 260,
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.CanResizeWithGrip,
            ShowInTaskbar = false
        };
        ThemedWindows.Prepare(window);
        window.SetResourceReference(BackgroundProperty, "AppBackgroundBrush");
        window.SetResourceReference(ForegroundProperty, "TextBrush");

        var panel = new DockPanel { Margin = new Thickness(20) };
        var hint = new TextBlock
        {
            Text = "支持键值作业条（客户: / 语对: / 窗口:）、多单 --- 分隔，或直接从表格复制的 TSV / CSV 行。无法识别的文本会进入待识别，绝不写入个人待办。",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        if (correction is not null) hint.Text = $"来源：{correction.Origin}\n以下是已有摘录，可补写或替换为原文。使用「客户:」「语对:」「窗口:」等字段，解析后仍需确认。";
        DockPanel.SetDock(hint, Dock.Top);
        panel.Children.Add(hint);

        string? submitted = null;
        var box = new TextBox
        {
            Text = correction?.Excerpt ?? "",
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MinHeight = 140,
            Padding = new Thickness(10, 8, 10, 8)
        };
        box.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        box.SetResourceReference(Control.BackgroundProperty, "SurfaceStrongBrush");
        AutomationProperties.SetName(box, "进件文本输入框");

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var cancel = new Button { Content = "取消", MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Style = (Style)Application.Current.FindResource("GhostButton") };
        cancel.Click += (_, _) => window.Close();
        var submit = new Button { Content = correction is null ? "放入进件槽" : "重新解析", MinWidth = 108 };
        submit.Click += (_, _) =>
        {
            if (validate?.Invoke(box.Text) is { } error)
            {
                hint.Text = error;
                hint.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
                box.Focus();
                return;
            }
            submitted = box.Text;
            window.DialogResult = true;
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(submit);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(box);

        window.Content = panel;
        window.Loaded += (_, _) => { DesktopLayout.FitDialog(window); box.Focus(); };
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { window.Close(); e.Handled = true; } };
        return window.ShowDialog() == true ? submitted : null;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        int? fileCount = null;
        if (!string.IsNullOrWhiteSpace(_filesBox.Text))
        {
            if (!int.TryParse(_filesBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCount) || parsedCount < 0)
            {
                _errorText.Text = "文件数请填写非负整数，或留空。";
                _errorText.Visibility = Visibility.Visible;
                _filesBox.Focus();
                return;
            }
            fileCount = parsedCount;
        }

        var windowStart = _startPicker.SelectedDate?.Date;
        var windowEnd = _endPicker.SelectedDate?.Date;
        if (windowStart is { } ws && windowEnd is { } we && ws > we)
        {
            _errorText.Text = "窗口开始日期不能晚于截止日期。";
            _errorText.Visibility = Visibility.Visible;
            _startPicker.Focus();
            return;
        }

        var draft = new JobDraft
        {
            Client = _clientBox.Text.Trim(),
            Source = _sourceBox.Text.Trim(),
            Project = _projectBox.Text.Trim(),
            LanguagePair = _pairBox.Text.Trim(),
            VolumeText = _volumeBox.Text.Trim(),
            FileCount = fileCount,
            WindowStart = windowStart,
            WindowEnd = windowEnd,
            MissingFiles = SplitList(_missingBox.Text),
            ReceivedFiles = SplitList(_receivedBox.Text)
        };

        if (!draft.HasSignal)
        {
            _errorText.Text = "请至少填写客户、来源、语对、数量或窗口日期中的一项。仅项目名不能确认为作业单。";
            _errorText.Visibility = Visibility.Visible;
            _clientBox.Focus();
            return;
        }

        Result = draft;
        DialogResult = true;
    }

    private static List<string> SplitList(string text)
        => (text ?? "")
            .Split([';', '；', ',', '，', '、', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static TextBox FieldBox(string initial, string tip)
    {
        var box = new TextBox
        {
            Text = initial,
            MinHeight = 36,
            Padding = new Thickness(8, 6, 8, 6),
            ToolTip = tip
        };
        box.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        box.SetResourceReference(Control.BackgroundProperty, "SurfaceStrongBrush");
        AutomationProperties.SetName(box, tip);
        return box;
    }

    private static DatePicker FieldDate(DateTime? initial, string tip)
    {
        var picker = new DatePicker
        {
            SelectedDate = initial,
            MinHeight = 36,
            ToolTip = tip
        };
        picker.SetResourceReference(Control.ForegroundProperty, "DateTextBrush");
        picker.SetResourceReference(Control.BackgroundProperty, "DateSurfaceBrush");
        picker.DateValidationError += (_, e) => e.ThrowException = false;
        AutomationProperties.SetName(picker, tip);
        return picker;
    }

    private static StackPanel Labeled(string caption, UIElement field)
    {
        var group = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var label = new TextBlock { Text = caption, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        group.Children.Add(label);
        group.Children.Add(field);
        return group;
    }

    private static Grid TwoColumn(string leftCaption, UIElement left, string rightCaption, UIElement right)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var leftGroup = Labeled(leftCaption, left);
        var rightGroup = Labeled(rightCaption, right);
        Grid.SetColumn(rightGroup, 2);
        grid.Children.Add(leftGroup);
        grid.Children.Add(rightGroup);
        return grid;
    }
}
