using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;

namespace DeskTodoWidget.Services;

/// <summary>
/// Uses the approved offline HS icon for the tray and taskbar.
/// </summary>
public static class AppIconFactory
{
    public static Drawing.Icon CreateTrayIcon(WidgetThemeDefinition theme, MediaColor preferredText)
    {
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/hs-icon.ico"))
            ?? throw new InvalidOperationException("The embedded HS icon is missing.");
        using var stream = resource.Stream;
        using var icon = new Drawing.Icon(stream, new Drawing.Size(32, 32));
        return (Drawing.Icon)icon.Clone();
    }

    public static ImageSource CreateWindowIcon(WidgetThemeDefinition theme, MediaColor preferredText)
    {
        using var icon = CreateTrayIcon(theme, preferredText);
        var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
            icon.Handle,
            Int32Rect.Empty,
            BitmapSizeOptions.FromWidthAndHeight(32, 32));
        source.Freeze();
        return source;
    }

    public static void ApplyTrayMenuTheme(
        Forms.ContextMenuStrip menu,
        WidgetThemeDefinition theme,
        WidgetTextDefinition text)
    {
        var background = Drawing.Color.White;
        var surface = ToDrawing(theme.Start);
        var hover = ToDrawing(theme.End);
        var border = ToDrawing(theme.Border);
        var foreground = ToDrawing(text.Primary);
        var muted = ToDrawing(text.Secondary);

        menu.BackColor = background;
        menu.ForeColor = foreground;
        menu.Padding = new Forms.Padding(8);
        menu.ShowImageMargin = false;
        menu.ShowCheckMargin = true;
        menu.DropShadowEnabled = true;
        menu.Renderer = new MetalMenuRenderer(theme, new TrayColorTable(background, surface, hover, border));

        foreach (Forms.ToolStripItem item in menu.Items)
        {
            item.BackColor = Drawing.Color.Transparent;
            item.ForeColor = item is Forms.ToolStripSeparator ? muted : foreground;
            item.Padding = item is Forms.ToolStripSeparator
                ? Forms.Padding.Empty
                : new Forms.Padding(10, 7, 10, 7);
        }
    }

    private sealed class MetalMenuRenderer(WidgetThemeDefinition theme, Forms.ProfessionalColorTable table) : Forms.ToolStripProfessionalRenderer(table)
    {
        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
        {
            var bounds=e.AffectedBounds; if(bounds.Width<=0 || bounds.Height<=0)return;
            using var brush=new System.Drawing.Drawing2D.LinearGradientBrush(bounds,Drawing.Color.White,Drawing.Color.White,70F);
            var palette=WidgetThemeCatalog.CreateMetalBrush(theme,true);
            brush.InterpolationColors=new ColorBlend { Colors=palette.GradientStops.Select(x=>ToDrawing(x.Color)).ToArray(),Positions=palette.GradientStops.Select(x=>(float)x.Offset).ToArray() };
            e.Graphics.FillRectangle(brush,bounds);
        }
    }

    private static Drawing.Color EnsureVisibleForeground(MediaColor color)
    {
        return TypographySettings.Contrast(color, MediaColor.FromRgb(235,240,246)) >= 4.5
            ? ToDrawing(color) : Drawing.Color.FromArgb(36,52,75);
    }

    private static MediaColor Darken(MediaColor color, double factor)
        => MediaColor.FromRgb(
            (byte)Math.Clamp(Math.Round(color.R * factor), 0, 255),
            (byte)Math.Clamp(Math.Round(color.G * factor), 0, 255),
            (byte)Math.Clamp(Math.Round(color.B * factor), 0, 255));

    private static Drawing.Color ToDrawing(MediaColor color, int alpha = 255)
        => Drawing.Color.FromArgb(alpha, color.R, color.G, color.B);

    private static GraphicsPath RoundedRectangle(Drawing.RectangleF bounds, float radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint handle);

    private sealed class TrayColorTable(
        Drawing.Color background,
        Drawing.Color surface,
        Drawing.Color hover,
        Drawing.Color border) : Forms.ProfessionalColorTable
    {
        public override Drawing.Color ToolStripDropDownBackground => background;
        public override Drawing.Color ImageMarginGradientBegin => background;
        public override Drawing.Color ImageMarginGradientMiddle => background;
        public override Drawing.Color ImageMarginGradientEnd => background;
        public override Drawing.Color MenuBorder => border;
        public override Drawing.Color MenuItemBorder => border;
        public override Drawing.Color MenuItemSelected => hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => hover;
        public override Drawing.Color MenuItemPressedGradientBegin => surface;
        public override Drawing.Color MenuItemPressedGradientMiddle => surface;
        public override Drawing.Color MenuItemPressedGradientEnd => surface;
        public override Drawing.Color SeparatorDark => border;
        public override Drawing.Color SeparatorLight => background;
    }
}
