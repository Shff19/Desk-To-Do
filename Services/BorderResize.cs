using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskTodoWidget.Services;

// Transparent WPF windows do not reliably receive native non-client resize hits.
internal static class BorderResize
{
    public static void Attach(Window window, Action? completed = null)
    {
        if (window.Content is not UIElement content) return;
        window.Content = null;
        var root = new Grid();
        root.Children.Add(content);
        window.Content = root;
        foreach (var edge in new[] { "W", "E", "N", "S", "NW", "NE", "SW", "SE" })
        {
            var corner = edge.Length == 2;
            var visual = new FrameworkElementFactory(typeof(Border));
            visual.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var thumb = new Thumb
            {
                Name = "Resize" + edge,
                Width = corner || edge is "W" or "E" ? 8 : double.NaN,
                Height = corner || edge is "N" or "S" ? 8 : double.NaN,
                HorizontalAlignment = edge.Contains('W') ? HorizontalAlignment.Left : edge.Contains('E') ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
                VerticalAlignment = edge.Contains('N') ? VerticalAlignment.Top : edge.Contains('S') ? VerticalAlignment.Bottom : VerticalAlignment.Stretch,
                Cursor = edge is "W" or "E" ? Cursors.SizeWE : edge is "N" or "S" ? Cursors.SizeNS : edge is "NW" or "SE" ? Cursors.SizeNWSE : Cursors.SizeNESW,
                ToolTip = "拖动边缘调整窗口大小",
                Template = new ControlTemplate(typeof(Thumb)) { VisualTree = visual }
            };
            System.Windows.Automation.AutomationProperties.SetName(thumb, "调整窗口大小 " + edge);
            thumb.DragDelta += (_, e) => Resize(window, edge, e.HorizontalChange, e.VerticalChange);
            thumb.DragCompleted += (_, _) => completed?.Invoke();
            root.Children.Add(thumb);
        }
    }

    internal static void Resize(Window window, string edge, double dx, double dy)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy)) return;
        var area = DesktopLayout.WorkAreaForWindow(window);
        var width = window.ActualWidth;
        var height = window.ActualHeight;
        window.SizeToContent = SizeToContent.Manual;
        var maxWidth = Math.Max(window.MinWidth, Math.Min(window.MaxWidth, area.Width));
        var maxHeight = Math.Max(window.MinHeight, Math.Min(window.MaxHeight, area.Height));
        var nextWidth = Math.Clamp(width + (edge.Contains('W') ? -dx : edge.Contains('E') ? dx : 0), window.MinWidth, maxWidth);
        var nextHeight = Math.Clamp(height + (edge.Contains('N') ? -dy : edge.Contains('S') ? dy : 0), window.MinHeight, maxHeight);
        if (edge.Contains('W')) window.Left += width - nextWidth;
        if (edge.Contains('N')) window.Top += height - nextHeight;
        window.Width = nextWidth;
        window.Height = nextHeight;
    }
}
