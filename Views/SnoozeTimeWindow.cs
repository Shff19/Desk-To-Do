using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

internal static class SnoozeTimeWindow
{
    public static bool TryPick(Window owner, DateTime initial, out DateTime when)
    {
        when = initial;
        var window = new Window
        {
            Title = "选择提醒时间",
            Width = 340,
            Height = 196,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner,
            ShowInTaskbar = false
        };
        ThemedWindows.Prepare(window);
        var date = new DatePicker { SelectedDate = initial.Date, Margin = new Thickness(0, 0, 0, 8) };
        var time = new TextBox { Text = initial.ToString("HH:mm", CultureInfo.InvariantCulture), MinHeight = 32, Margin = new Thickness(0, 0, 0, 12) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "确定", IsDefault = true, MinWidth = 72, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 6, 10, 6) };
        var cancel = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Padding = new Thickness(10, 6, 10, 6) };
        DateTime? picked = null;
        ok.Click += (_, _) =>
        {
            if (date.SelectedDate is not DateTime day
                || !DateTime.TryParseExact(time.Text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock))
            {
                ThemedMessageBox.Show(window, "时间请写成 09:30 这样的格式。", "选择提醒时间");
                return;
            }

            picked = day.Date.Add(clock.TimeOfDay);
            window.DialogResult = true;
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var body = new StackPanel { Margin = new Thickness(16) };
        body.Children.Add(new TextBlock { Text = "日期", Margin = new Thickness(0, 0, 0, 4) });
        body.Children.Add(date);
        body.Children.Add(new TextBlock { Text = "时间", Margin = new Thickness(0, 0, 0, 4) });
        body.Children.Add(time);
        body.Children.Add(buttons);
        window.Content = body;
        if (window.ShowDialog() != true || picked is null)
        {
            return false;
        }

        when = picked.Value;
        return true;
    }
}
