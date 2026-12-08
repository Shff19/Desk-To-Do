using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

internal static class ThemedWindows
{
    public static Func<WidgetSettings> Settings { get; set; } = () => new WidgetSettings();
    private static readonly List<(WeakReference<Window> Window, Border Surface, bool FollowWidget)> Windows = [];
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> Prepared = new();

    public static void Prepare(Window window, bool followWidget = false)
    {
        if (Prepared.TryGetValue(window, out _)) return;
        Prepared.Add(window, new object());
        var resizable = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        if (resizable) { window.MinWidth = Math.Max(320, window.MinWidth); window.MinHeight = Math.Max(180, window.MinHeight); }
        window.WindowStyle = WindowStyle.None;
        window.AllowsTransparency = true;
        window.Background = Brushes.Transparent;
        window.Closed += (_, _) => Windows.RemoveAll(item => item.Window.TryGetTarget(out var target) && target == window);
        window.Loaded += (_, _) =>
        {
            if (window.Content is not UIElement content || Windows.Any(item => item.Window.TryGetTarget(out var target) && target == window)) return;
            window.Content = null;
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            grid.RowDefinitions.Add(new RowDefinition());
            var header = new Grid { Background = Brushes.Transparent, Margin = new Thickness(12,0,6,0) };
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold };
            title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Title") { Source = window });
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            header.Children.Add(title);
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            void Add(string label, string tip, Action action)
            {
                var button = new Button { Content = label, Width = 30, Height = 26, Margin = new Thickness(2), Padding = new Thickness(0), ToolTip = tip, Style = (Style)Application.Current.FindResource("GhostButton") };
                button.Click += (_, e) => { e.Handled = true; action(); };
                actions.Children.Add(button);
            }
            if (window.ShowInTaskbar) Add("−", "最小化", () => window.WindowState = WindowState.Minimized);
            if (resizable && window.ShowInTaskbar) Add("□", "最大化 / 还原", () => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
            Add("×", "关闭", window.Close);
            Grid.SetColumn(actions,1); header.Children.Add(actions);
            header.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == title || e.OriginalSource == header) { window.DragMove(); e.Handled = true; } };
            grid.Children.Add(header); Grid.SetRow(content,1); grid.Children.Add(content);
            var surface = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = grid };
            window.Content = surface;
            Windows.Add((new WeakReference<Window>(window), surface, followWidget));
            if (resizable) BorderResize.Attach(window);
            Refresh();
        };
    }

    public static void Refresh()
    {
        var settings = Settings();
        Windows.RemoveAll(item => !item.Window.TryGetTarget(out _));
        foreach (var item in Windows)
        {
            if (!item.Window.TryGetTarget(out var window)) continue;
            window.Background = Brushes.Transparent;
            // Never fade text and controls through legacy whole-window opacity.
            // Desktop calendars share the widget backdrop; working dialogs stay solid.
            window.Opacity = 1;
            item.Surface.Background = item.FollowWidget
                ? WidgetThemeCatalog.CreateWidgetBackground(settings.WidgetTheme, settings.BackgroundOpacityPercent)
                : new SolidColorBrush(WidgetThemeCatalog.GetTheme(settings.WidgetTheme).Start);
            item.Surface.BorderBrush = new SolidColorBrush(WidgetThemeCatalog.GetTheme(settings.WidgetTheme).Border);
        }
    }
}

internal static class ThemedMessageBox
{
    public static MessageBoxResult Show(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
        => Show(null, message, title, buttons, image, defaultResult);

    public static MessageBoxResult Show(Window? owner, string message, string title, MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        owner ??= Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        var window = new Window { Title = title, Width = 430, SizeToContent = SizeToContent.Height, MaxHeight = 560,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner };
        if (owner?.IsVisible == true) { window.Owner = owner; window.Topmost = owner.Topmost; }
        var panel = new StackPanel { Margin = new Thickness(22,16,22,20) };
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        panel.Children.Add(new ScrollViewer { Content = text, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,20,0,0) };
        var result = buttons switch
        {
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.OKCancel or MessageBoxButton.YesNoCancel => MessageBoxResult.Cancel,
            _ => MessageBoxResult.OK
        };
        void Add(string label, MessageBoxResult choice)
        {
            var button = new Button { Content = label, MinWidth = 78, Margin = new Thickness(6,0,0,0), IsDefault = defaultResult == choice || defaultResult == MessageBoxResult.None && choice == result };
            button.Click += (_, _) => { result = choice; window.Close(); }; row.Children.Add(button);
        }
        // Every button must map to a distinct result; YesNoCancel previously produced two "取消" buttons.
        switch (buttons)
        {
            case MessageBoxButton.YesNoCancel:
                Add("是", MessageBoxResult.Yes);
                Add("否", MessageBoxResult.No);
                Add("取消", MessageBoxResult.Cancel);
                break;
            case MessageBoxButton.YesNo:
                Add("确定", MessageBoxResult.Yes);
                Add("取消", MessageBoxResult.No);
                break;
            case MessageBoxButton.OKCancel:
                Add("确定", MessageBoxResult.OK);
                Add("取消", MessageBoxResult.Cancel);
                break;
            default:
                Add("确定", MessageBoxResult.OK);
                break;
        }
        panel.Children.Add(row); window.Content = panel;
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { window.Close(); e.Handled = true; } };
        ThemedWindows.Prepare(window); window.ShowDialog(); return result;
    }
}
