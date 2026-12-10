using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

internal partial class WorkspaceSearchWindow : Window
{
    private readonly List<WorkspaceHit> _entries;
    private readonly Action<string>? _quickAdd;
    private int _visibleCount;

    internal WorkspaceHit? Selection => Results.SelectedItem as WorkspaceHit;
    internal Action? ChosenAction { get; private set; }

    internal WorkspaceSearchWindow(List<WorkspaceHit> entries, Action<string>? quickAdd = null)
    {
        _entries = entries;
        _quickAdd = quickAdd;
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

    private void Results_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateHint();

    private void ApplyQuery()
    {
        var items = PaletteQuery.Filter(_entries, QueryBox.Text, _quickAdd);
        _visibleCount = items.Count;
        var view = new ListCollectionView(items);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(WorkspaceHit.Group)));
        Results.ItemsSource = view;
        Results.SelectedIndex = items.Count == 0 ? -1 : 0;
        UpdateHint();
        if (Selection is not null) Results.ScrollIntoView(Selection);
    }

    private void UpdateHint()
    {
        if (Hint is null) return;
        if (_visibleCount == 0)
        {
            Hint.Text = QueryBox.Text.Trim().StartsWith('+') || QueryBox.Text.Trim().StartsWith('＋')
                ? "继续输入待办内容，按 Enter 快速创建 · Esc 返回"
                : "没有匹配的结果 · 输入「>」筛命令 · 输入「+ 内容」新建待办";
            return;
        }

        if (Selection is { CompleteAction: not null, FocusAction: not null })
        {
            Hint.Text = $"{_visibleCount} 项 · Enter 详情 · Shift+Enter 完成 · Alt+Enter 专注 25m · Esc 返回";
            return;
        }

        Hint.Text = $"{_visibleCount} 项 · > 命令 · + 新建 · ↑↓ 选择 · Enter 执行 · Esc 返回";
    }

    private void Accept(Action? action)
    {
        if (action is null) return;
        ChosenAction = action;
        DialogResult = true;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { DialogResult = false; e.Handled = true; }
        else if (key == Key.Enter && Selection is { } hit)
        {
            var modifiers = Keyboard.Modifiers;
            if (modifiers == ModifierKeys.Shift && hit.CompleteAction is not null) Accept(hit.CompleteAction);
            else if (modifiers == ModifierKeys.Alt && hit.FocusAction is not null) Accept(hit.FocusAction);
            else Accept(hit.Open);
            e.Handled = true;
        }
        else if (key is Key.Up or Key.Down && Results.Items.Count > 0)
        {
            var count = Results.Items.Count;
            var next = Results.SelectedIndex < 0
                ? 0
                : (Results.SelectedIndex + (key == Key.Down ? 1 : count - 1)) % count;
            Results.SelectedIndex = next;
            Results.ScrollIntoView(Results.SelectedItem);
            e.Handled = true;
        }
    }

    private void Results_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin && ItemsControl.ContainerFromElement(Results, origin) is ListBoxItem && Selection is { } hit)
            Accept(hit.Open);
    }
}
