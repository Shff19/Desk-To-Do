using System.Windows;
using System.Windows.Media;
using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

public static class TypographySettings
{
    public const string DefaultFontFamily = "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft YaHei";
    public static double Contrast(Color a, Color b)
    {
        static double L(Color c) { static double V(byte x) { var v=x/255.0;return v<=0.04045?v/12.92:Math.Pow((v+0.055)/1.055,2.4); } return 0.2126*V(c.R)+0.7152*V(c.G)+0.0722*V(c.B); }
        var x=L(a);var y=L(b);return (Math.Max(x,y)+0.05)/(Math.Min(x,y)+0.05);
    }
    public static FontFamily Family(string? value) => new(string.IsNullOrWhiteSpace(value) ? DefaultFontFamily : value);
    public static double Size(double value) => double.IsFinite(value) ? Math.Clamp(value, 10, 24) : 14;
    internal static Color MenuColor(WidgetSettings settings)
    {
        var menuColor = WidgetThemeCatalog.TryNormalizeTextColor(settings.MenuTextColor, out var normalized, out _) ? normalized : "#24344B";
        var menuKey = WidgetThemeCatalog.ReadableTextKey(settings.WidgetTheme, "custom", menuColor);
        return WidgetThemeCatalog.GetText(menuKey, menuColor).Primary;
    }
    public static void Apply(WidgetSettings settings)
    {
        var r = Application.Current.Resources;
        var menu = MenuColor(settings);
        r["TextBrush"] = new SolidColorBrush(menu);
        r["MenuTextBrush"] = new SolidColorBrush(menu);
        r["MutedTextBrush"] = new SolidColorBrush(menu);
        r["MenuFontFamily"] = Family(settings.MenuFontFamily);
        r["MenuFontSize"] = Size(settings.MenuFontSize);
        r["MenuFontWeight"] = settings.MenuBold ? FontWeights.Bold : FontWeights.Normal;
        r["MenuFontStyle"] = settings.MenuItalic ? FontStyles.Italic : FontStyles.Normal;
        var textKey = WidgetThemeCatalog.ReadableTextKey(settings.WidgetTheme, settings.WidgetTextColor, settings.WidgetCustomTextColor);
        var text = WidgetThemeCatalog.GetText(textKey, settings.WidgetCustomTextColor);
        r["TaskTextBrush"] = new SolidColorBrush(text.Primary);
        r["TaskMutedTextBrush"] = new SolidColorBrush(text.Secondary);
        r["TaskFontFamily"] = Family(settings.TaskFontFamily);
        r["TaskFontSize"] = Size(settings.TaskFontSize);
        r["TaskFontWeight"] = settings.TaskBold ? FontWeights.Bold : FontWeights.Normal;
        r["TaskFontStyle"] = settings.TaskItalic ? FontStyles.Italic : FontStyles.Normal;
    }
}
