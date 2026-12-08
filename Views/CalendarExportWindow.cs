using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

internal sealed class CalendarExportWindow : Window
{
    private readonly AppRuntime _runtime;
    private readonly ComboBox _range = new() { MinWidth = 180 };
    private readonly DatePicker _start = new() { MinHeight = 40 };
    private readonly DatePicker _end = new() { MinHeight = 40 };
    private readonly ComboBoxItem _custom = new() { Content = "自定义", Tag = "custom" };
    private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,12,0,8) };
    private readonly Button _confirm = new() { Content = "选择文件并导出…", IsDefault = true, Margin = new Thickness(8,0,0,0) };
    private DateTime _anchor;
    private bool _updating, _invalidStart, _invalidEnd;
    internal bool IsCustom => ReferenceEquals(_range.SelectedItem, _custom);
    internal CalendarView SelectedView => _range.SelectedItem is ComboBoxItem { Tag: CalendarView view } ? view : CalendarView.Day;
    private bool AllDates => !IsCustom && SelectedView == CalendarView.All;
    internal DateTime? StartDate => _start.SelectedDate?.Date;
    internal DateTime? EndDate => _end.SelectedDate?.Date;
    internal bool CanExport => AllDates || !_invalidStart && !_invalidEnd && StartDate.HasValue && EndDate.HasValue && StartDate <= EndDate;
    internal string SelectedScope => AllDates ? "全部事项（含无日期）" : $"{StartDate:yyyy/M/d} – {EndDate:yyyy/M/d}";
    internal TodoTask[] SelectedTasks => !CanExport ? [] : AllDates
        ? _runtime.State.Tasks.Where(t => !t.IsDeleted).ToArray()
        : _runtime.State.Tasks.Where(t => !t.IsDeleted && TaskExport.DateOf(t) is { } date && date >= StartDate && date <= EndDate).ToArray();

    internal CalendarExportWindow(AppRuntime runtime, DateTime date, CalendarView view)
    {
        _runtime = runtime; _anchor = date.Date;
        Title = "导出事项"; Width = 450; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemedWindows.Prepare(this); SetResourceReference(ForegroundProperty, "TextBrush");
        var panel = new StackPanel { Margin = new Thickness(20,12,20,20) };
        panel.Children.Add(new TextBlock { Text = "导出范围", Margin = new Thickness(0,0,0,6) });
        foreach (var mode in Enum.GetValues<CalendarView>())
        {
            var item = new ComboBoxItem { Content = CalendarLayout.Name(mode), Tag = mode };
            _range.Items.Add(item); if (mode == view) _range.SelectedItem = item;
        }
        _range.Items.Add(_custom); panel.Children.Add(_range);
        panel.Children.Add(new TextBlock { Text = "导出日期", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,12,0,6) });
        panel.Children.Add(new TextBlock { Text = "起始日期", Margin = new Thickness(0,0,0,4) }); panel.Children.Add(_start);
        panel.Children.Add(new TextBlock { Text = "截止日期（包含当天）", Margin = new Thickness(0,8,0,4) }); panel.Children.Add(_end);
        System.Windows.Automation.AutomationProperties.SetName(_start, "导出起始日期");
        System.Windows.Automation.AutomationProperties.SetName(_end, "导出截止日期");
        _preview.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush"); panel.Children.Add(_preview);
        var hint = new TextBlock { Text = "选择日、周、月等范围自动匹配日期；修改日期自动切换为自定义。全部不限制日期。包含已完成及未完成事项，不含回收站；ICS 不包含无日期事项。", TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0,0,0,16) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush"); panel.Children.Add(hint);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消", IsCancel = true }; cancel.Click += (_, _) => DialogResult = false;
        _confirm.Click += (_, _) => { if (CanExport) DialogResult = true; };
        actions.Children.Add(cancel); actions.Children.Add(_confirm); panel.Children.Add(actions); Content = panel;
        _range.SelectionChanged += (_, _) => { if (!_updating) ApplyRange(); };
        _start.SelectedDateChanged += (_, _) => DateEdited(true);
        _end.SelectedDateChanged += (_, _) => DateEdited(false);
        _start.DateValidationError += (_, e) => { e.ThrowException = false; _invalidStart = true; RefreshPreview(); };
        _end.DateValidationError += (_, e) => { e.ThrowException = false; _invalidEnd = true; RefreshPreview(); };
        ApplyRange();
    }

    private void ApplyRange()
    {
        _updating = true;
        try
        {
            if (AllDates) { _start.SelectedDate = null; _end.SelectedDate = null; _start.Text = _end.Text = ""; }
            else if (IsCustom) { _start.SelectedDate ??= _anchor; _end.SelectedDate ??= _anchor; }
            else { var bounds = CalendarLayout.Range(_anchor, SelectedView); _start.SelectedDate = null; _end.SelectedDate = null; _start.SelectedDate = bounds.Start; _end.SelectedDate = bounds.End; }
            if (!IsCustom) _invalidStart = _invalidEnd = false;
        }
        finally { _updating = false; }
        RefreshPreview();
    }

    private void DateEdited(bool start)
    {
        if (_updating) return;
        if (start) { _invalidStart = false; if (StartDate.HasValue) _anchor = StartDate.Value; }
        else _invalidEnd = false;
        _updating = true; try { _range.SelectedItem = _custom; } finally { _updating = false; }
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        _start.IsEnabled = _end.IsEnabled = !AllDates;
        _confirm.IsEnabled = CanExport;
        _preview.Text = CanExport ? $"{SelectedScope} · 共 {SelectedTasks.Length} 项"
            : _invalidStart || _invalidEnd || !StartDate.HasValue || !EndDate.HasValue ? "请选择有效的起始日期和截止日期。" : "截止日期不能早于起始日期。";
    }
}
