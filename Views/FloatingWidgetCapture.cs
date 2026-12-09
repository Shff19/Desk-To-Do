using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private QuickField _literalFields;
    private Action? _returnCaptureFocus;
    private bool _hideAfterCapture;

    internal void ShowQuickCaptureFromHotkey(Action? returnFocus)
    {
        if (returnFocus is not null)
        {
            if (_returnCaptureFocus is null) _hideAfterCapture = !IsVisible;
            _returnCaptureFocus = returnFocus;
        }
        ShowQuickCapture();
    }

    private void FinishHotkeyCapture()
    {
        var returnFocus = _returnCaptureFocus;
        _returnCaptureFocus = null;
        if (returnFocus is null || _runtime.HasUnsavedChanges) return;
        if (_hideAfterCapture) _runtime.SetWidgetVisibility(false);
        returnFocus();
    }

    private QuickCaptureResult ReadQuickInput(QuickField literal)
    {
        var today = DateTime.Today;
        var due = _quickCustomDue ? _quickDueDate : _quickDueDays is { } days ? today.AddDays(days) : (DateTime?)null;
        return QuickCaptureParser.Analyze(QuickTitleBox.Text, due, QuickProjectBox.Text, today, literal);
    }

    private void RefreshQuickPreview()
    {
        var recognized = ReadQuickInput(QuickField.None);
        var result = _literalFields == QuickField.None ? recognized : ReadQuickInput(_literalFields);
        QuickPreviewTitle.Text = result.Title.Length == 0 ? "只写标题将放入个人待整理，无截止日。"
            : $"{(result.Fields == QuickField.None ? "个人待整理" : "待办")}：{result.Title}";
        ShowField(PreviewDeadline, QuickField.Deadline, $"截止 {recognized.DueDate:M/d}");
        ShowField(PreviewReminder, QuickField.Reminder, $"提醒 {recognized.ReminderAt:M/d HH:mm}");
        ShowField(PreviewProject, QuickField.Project, $"项目 {recognized.Project}");
        ShowField(PreviewPriority, QuickField.Priority, recognized.Priority switch
        {
            TodoPriority.High => "高优先级", TodoPriority.Urgent => "紧急", TodoPriority.Low => "低优先级", _ => "普通优先级"
        });

        void ShowField(CheckBox box, QuickField field, string label)
        {
            box.Tag = field;
            box.Content = label;
            box.Visibility = recognized.Fields.HasFlag(field) ? Visibility.Visible : Visibility.Collapsed;
            box.IsChecked = !_literalFields.HasFlag(field);
            box.SetResourceReference(ForegroundProperty, "TextBrush");
        }
    }

    private void QuickField_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: QuickField field } box) return;
        if (box.IsChecked == true) _literalFields &= ~field;
        else _literalFields |= field;
        SaveQuickDraft();
    }

    private void PasteSource_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var files = Clipboard.GetFileDropList();
            if (files.Count == 1) QuickSourceBox.Text = files[0] ?? "";
            else if (Clipboard.ContainsText()) QuickSourceBox.Text = Clipboard.GetText().Trim();
            else QuickSourceBox.Focus();
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException) { QuickSourceBox.Focus(); }
    }

    private void ClearQuickDraft()
    {
        _draftTimer.Stop();
        _runtime.State.QuickDraft = new();
        RestoreQuickDraft();
        QuickDateError.Visibility = Visibility.Collapsed;
    }

}
