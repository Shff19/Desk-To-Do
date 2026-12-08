using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class StickyNoteEditorWindow : Window
{
    private readonly StickyNote _workingCopy;

    public StickyNoteEditorWindow(StickyNote? note)
    {
        _workingCopy = note?.Clone() ?? new StickyNote();
        InitializeComponent();
        ThemedWindows.Prepare(this);
        Loaded += (_,_) => DeskTodoWidget.Services.DesktopLayout.FitDialog(this);
        EditorTitleText.Text = note is null ? "新建醒目便签" : "编辑醒目便签";
        TitleBox.Text = _workingCopy.Title;
        ContentBox.Text = _workingCopy.Content;
        DesktopVisibleCheckBox.IsChecked = _workingCopy.DesktopVisible;
        PinOnTopCheckBox.IsChecked = _workingCopy.PinOnTop;
        SelectColor(_workingCopy.Color);
        TitleBox.Focus();
    }

    public StickyNote? Result { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _workingCopy.Title = TitleBox.Text;
        _workingCopy.Content = ContentBox.Text.Trim();
        _workingCopy.Color = (ColorBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "#FFF4B8";
        _workingCopy.DesktopVisible = DesktopVisibleCheckBox.IsChecked == true;
        _workingCopy.PinOnTop = PinOnTopCheckBox.IsChecked == true;
        _workingCopy.UpdatedAt = DateTime.Now;
        Result = _workingCopy;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void SelectColor(string color)
    {
        foreach (var item in ColorBox.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), color, StringComparison.OrdinalIgnoreCase))
            {
                ColorBox.SelectedItem = item;
                return;
            }
        }

        ColorBox.SelectedIndex = 0;
    }
}
