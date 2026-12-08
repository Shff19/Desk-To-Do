using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskTodoWidget.Services;

public static class ShortcutIcons
{
    public static readonly string[] Presets = ["↗", "📁", "📄", "🌐", "✉", "📅", "📝", "⭐", "💼", "🎨", "🎵", "⚡", "🔍", "📊", "💻", "☁"];
    public static FrameworkElement Create(string? value, double size = 20)
    {
        if (value?.StartsWith("data:image/png;base64,", StringComparison.Ordinal) == true)
        {
            try
            {
                var bytes = Convert.FromBase64String(value[22..]);
                using var stream = new MemoryStream(bytes);
                var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 128; image.StreamSource = stream; image.EndInit(); image.Freeze();
                return new Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
            }
            catch (Exception e) when (e is FormatException or IOException or NotSupportedException or ArgumentException) { value = "↗"; }
        }
        return new TextBlock { Text = value ?? "↗", FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI Symbol"), FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }
    public static string Import(string path)
    {
        if (new FileInfo(path).Length > 5 * 1024 * 1024) throw new IOException("请选择小于 5 MB 的图片。");
        using var stream = File.OpenRead(path);
        var source = new BitmapImage(); source.BeginInit(); source.CacheOption = BitmapCacheOption.OnLoad;
        source.DecodePixelWidth = 128; source.StreamSource = stream; source.EndInit(); source.Freeze();
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(source));
        using var output = new MemoryStream(); encoder.Save(output);
        return "data:image/png;base64," + Convert.ToBase64String(output.ToArray());
    }
}
