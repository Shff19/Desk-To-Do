using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

internal partial class WorkspaceSearchWindow : Window
{
    private readonly List<WorkspaceHit> _entries;
    internal WorkspaceHit? Selection => Results.SelectedItem as WorkspaceHit;

    internal WorkspaceSearchWindow(List<WorkspaceHit> entries)
    {
        _entries = entries;
        InitializeComponent();
        ThemedWindows.Prepare(this);
        Loaded += (_, _) => { DesktopLayout.FitDialog(this); QueryBox.Focus(); };
        ApplyQuery();
    }

    internal static void Bind(Window window, AppRuntime runtime)
    {
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.K || Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            runtime.ShowWorkspaceSearch(window);
        };
    }

    private void Query_Changed(object sender, TextChangedEventArgs e)
    {
        if (Results is not null) ApplyQuery();
    }

    private void ApplyQuery()
    {
        var query = QueryBox.Text.Trim();
        var items = _entries.Where(hit => hit.Matches(query)).ToList();
        var view = new ListCollectionView(items);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(WorkspaceHit.Group)));
        Results.ItemsSource = view;
        Results.SelectedIndex = items.Count == 0 ? -1 : 0;
        Hint.Text = items.Count == 0 ? "没有匹配的结果。" : $"{items.Count} 项 · ↑↓ 选择 · Enter 打开 · Esc 返回";
        if (Selection is not null) Results.ScrollIntoView(Selection);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
        else if (e.Key == Key.Enter && Selection is not null) { DialogResult = true; e.Handled = true; }
        else if (e.Key is Key.Up or Key.Down && Results.Items.Count > 0)
        {
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Results.Items.Count - 1);
            Results.ScrollIntoView(Results.SelectedItem);
            e.Handled = true;
        }
    }

    private void Results_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin && ItemsControl.ContainerFromElement(Results, origin) is ListBoxItem && Selection is not null)
            DialogResult = true;
    }
}
