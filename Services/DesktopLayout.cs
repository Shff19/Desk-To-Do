using System.Windows;
using Forms = System.Windows.Forms;

namespace DeskTodoWidget.Services;

internal static class DesktopLayout
{
    public static Rect WorkAreaForWindow(Window window)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var area = Forms.Screen.FromHandle(handle).WorkingArea;
        var source = PresentationSource.FromVisual(window);
        var transform = source?.CompositionTarget?.TransformFromDevice ?? System.Windows.Media.Matrix.Identity;
        return new System.Windows.Media.MatrixTransform(transform).TransformBounds(new Rect(area.Left, area.Top, area.Width, area.Height));
    }
    public static void FitDialog(Window window)
    {
        var area = WorkAreaForWindow(window);
        var width = Math.Max(240, area.Width - 20);
        window.MinWidth = Math.Min(window.MinWidth, width); window.MaxWidth = width;
        var height=Math.Max(240,area.Height-20);
        window.MinHeight=Math.Min(window.MinHeight,height);window.MaxHeight=height;
        ClampWindow(window);
    }
    public static void ClampWindow(Window window)
    {
        var area = WorkAreaForWindow(window);
        var width = double.IsFinite(window.ActualWidth) && window.ActualWidth > 0 ? window.ActualWidth : double.IsFinite(window.Width) ? window.Width : 420;
        var height = double.IsFinite(window.ActualHeight) && window.ActualHeight > 0 ? window.ActualHeight : double.IsFinite(window.Height) ? window.Height : 300;
        window.Left = Math.Clamp(double.IsFinite(window.Left) ? window.Left : area.Left, area.Left, Math.Max(area.Left, area.Right - width));
        window.Top = Math.Clamp(double.IsFinite(window.Top) ? window.Top : area.Top, area.Top, Math.Max(area.Top, area.Bottom - height));
    }
}

