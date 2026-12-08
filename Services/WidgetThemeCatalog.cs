using System.Windows;
using System.Windows.Media;
using System.Globalization;

namespace DeskTodoWidget.Services;

public readonly record struct WidgetThemeDefinition(
    Color Start,
    Color Middle,
    Color End,
    Color Border,
    bool Dark = false);

public readonly record struct WidgetTextDefinition(
    Color Primary,
    Color Secondary,
    Color Muted);

public readonly record struct WidgetThemeChoice(
    string Key,
    string Label,
    WidgetThemeDefinition Palette);

public readonly record struct WidgetTextChoice(
    string Key,
    string Label,
    WidgetTextDefinition Palette);

/// <summary>
/// Shared visual language for the floating widget and every regular window.
/// Keeping the palette here prevents the two surfaces from drifting apart.
/// </summary>
public static class WidgetThemeCatalog
{
    public static IReadOnlyList<WidgetThemeChoice> ThemeChoices { get; } =
    [
        new("ink", "极光蓝", new(Color.FromRgb(236, 243, 255), Color.FromRgb(238, 239, 252), Color.FromRgb(231, 245, 242), Color.FromRgb(164, 182, 203))),
        new("mist", "晨雾", new(Color.FromRgb(243, 245, 247), Color.FromRgb(238, 241, 245), Color.FromRgb(232, 239, 240), Color.FromRgb(170, 183, 192))),
        new("ocean", "海蓝", new(Color.FromRgb(233, 245, 252), Color.FromRgb(227, 241, 250), Color.FromRgb(232, 238, 252), Color.FromRgb(158, 184, 204))),
        new("cobalt", "钴蓝", new(Color.FromRgb(238, 241, 255), Color.FromRgb(230, 237, 252), Color.FromRgb(233, 237, 250), Color.FromRgb(167, 181, 211))),
        new("arctic", "冰川", new(Color.FromRgb(239, 249, 252), Color.FromRgb(230, 243, 248), Color.FromRgb(232, 247, 243), Color.FromRgb(160, 190, 197))),
        new("violet", "雾紫", new(Color.FromRgb(244, 239, 251), Color.FromRgb(238, 232, 247), Color.FromRgb(241, 239, 250), Color.FromRgb(184, 171, 203))),
        new("aurora", "霓虹", new(Color.FromRgb(230, 247, 243), Color.FromRgb(238, 237, 252), Color.FromRgb(250, 237, 245), Color.FromRgb(179, 178, 205))),
        new("sunset", "暖霞", new(Color.FromRgb(255, 244, 235), Color.FromRgb(252, 237, 231), Color.FromRgb(248, 236, 241), Color.FromRgb(203, 178, 165))),
        new("coral", "珊瑚", new(Color.FromRgb(255, 241, 235), Color.FromRgb(252, 235, 234), Color.FromRgb(250, 238, 231), Color.FromRgb(204, 175, 165))),
        new("amber", "琥珀", new(Color.FromRgb(252, 246, 232), Color.FromRgb(248, 240, 223), Color.FromRgb(244, 238, 220), Color.FromRgb(195, 180, 150))),
        new("mint", "薄荷", new(Color.FromRgb(236, 248, 241), Color.FromRgb(229, 244, 237), Color.FromRgb(235, 247, 245), Color.FromRgb(160, 190, 175))),
        new("forest", "松林", new(Color.FromRgb(237, 244, 235), Color.FromRgb(229, 239, 231), Color.FromRgb(237, 241, 229), Color.FromRgb(168, 185, 160))),
        new("sakura", "樱粉", new(Color.FromRgb(255, 241, 245), Color.FromRgb(248, 235, 243), Color.FromRgb(245, 239, 248), Color.FromRgb(201, 174, 189))),
        new("graphite", "石墨", new(Color.FromRgb(242, 243, 245), Color.FromRgb(235, 238, 241), Color.FromRgb(229, 233, 237), Color.FromRgb(170, 179, 190))),
        new("night", "夜色", new(Color.FromRgb(28, 38, 54), Color.FromRgb(20, 28, 42), Color.FromRgb(14, 20, 32), Color.FromRgb(78, 98, 128), true)),
        new("carbon", "炭黑", new(Color.FromRgb(38, 38, 40), Color.FromRgb(28, 28, 30), Color.FromRgb(18, 18, 20), Color.FromRgb(92, 92, 98), true)),
        new("system", "跟随系统", new(Color.FromRgb(236, 243, 255), Color.FromRgb(238, 239, 252), Color.FromRgb(231, 245, 242), Color.FromRgb(164, 182, 203)))
    ];

    public static IReadOnlyList<WidgetTextChoice> TextChoices { get; } =
    [
        new("ice", "墨蓝", new(Color.FromRgb(36, 52, 75), Color.FromRgb(70, 86, 108), Color.FromRgb(83, 98, 120))),
        new("warm", "暖墨", new(Color.FromRgb(64, 55, 47), Color.FromRgb(98, 86, 74), Color.FromRgb(106, 94, 82))),
        new("mint", "松绿字", new(Color.FromRgb(36, 72, 61), Color.FromRgb(67, 100, 87), Color.FromRgb(80, 109, 97))),
        new("sky", "海蓝字", new(Color.FromRgb(35, 67, 92), Color.FromRgb(67, 95, 118), Color.FromRgb(80, 107, 128))),
        new("violet", "烟紫字", new(Color.FromRgb(67, 52, 82), Color.FromRgb(96, 81, 111), Color.FromRgb(108, 93, 122))),
        new("amber", "茶褐字", new(Color.FromRgb(73, 59, 34), Color.FromRgb(101, 86, 59), Color.FromRgb(112, 97, 71))),
        new("rose", "莓果字", new(Color.FromRgb(81, 52, 65), Color.FromRgb(112, 81, 94), Color.FromRgb(123, 93, 105))),
        new("neutral", "中性灰", new(Color.FromRgb(48, 56, 64), Color.FromRgb(81, 92, 102), Color.FromRgb(93, 104, 114))),
        new("paper", "浅色字", new(Color.FromRgb(236, 240, 244), Color.FromRgb(186, 196, 208), Color.FromRgb(150, 162, 176)))
    ];

    private static readonly IReadOnlyDictionary<string, WidgetThemeDefinition> Themes =
        ThemeChoices.ToDictionary(choice => choice.Key, choice => choice.Palette, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, WidgetTextDefinition> TextTones =
        TextChoices.ToDictionary(choice => choice.Key, choice => choice.Palette, StringComparer.OrdinalIgnoreCase);

    private static (ResourceDictionary? Resources, string Key) _appliedResources;

    public static WidgetThemeDefinition GetTheme(string? key)
    {
        var resolved = ResolveThemeKey(key);
        return Themes.TryGetValue(resolved, out var theme) ? theme : Themes["ink"];
    }

    public static string ResolveThemeKey(string? key)
    {
        if (string.Equals(key, "system", StringComparison.OrdinalIgnoreCase))
        {
            return SystemUsesLightApps() ? "ink" : "night";
        }

        return string.IsNullOrWhiteSpace(key) ? "ink" : key;
    }

    public static bool SystemUsesLightApps()
    {
        try
        {
            using var personalize = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return personalize?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }

    public static bool TextIsDark(WidgetTextDefinition text)
    {
        var luminance = (0.2126 * text.Primary.R + 0.7152 * text.Primary.G + 0.0722 * text.Primary.B) / 255.0;
        return luminance < 0.55;
    }

    public static string ReadableTextKey(string? themeKey, string? textKey, string? customColor)
    {
        var theme = GetTheme(themeKey);
        var stored = string.IsNullOrWhiteSpace(textKey) ? "ice" : textKey;
        if (theme.Dark && TextIsDark(GetText(stored, customColor)))
        {
            return "paper";
        }

        if (!theme.Dark && string.Equals(stored, "paper", StringComparison.OrdinalIgnoreCase))
        {
            return "ice";
        }

        return stored;
    }

    public static WidgetTextDefinition GetText(string? key, string? customColor = null)
    {
        if (string.Equals(key, "custom", StringComparison.OrdinalIgnoreCase)
            && TryNormalizeTextColor(customColor, out _, out var color))
        {
            return new WidgetTextDefinition(
                color,
                ScaleRgb(color, 0.82),
                ScaleRgb(color, 0.66));
        }

        return !string.IsNullOrWhiteSpace(key) && TextTones.TryGetValue(key, out var text)
            ? text
            : TextTones["ice"];
    }

    public static bool TryNormalizeTextColor(string? value, out string normalized, out Color color)
    {
        var hex = value?.Trim().TrimStart('#') ?? string.Empty;
        if (hex.Length == 6
            && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var packed))
        {
            color = Color.FromRgb(
                (byte)((packed >> 16) & 0xFF),
                (byte)((packed >> 8) & 0xFF),
                (byte)(packed & 0xFF));
            normalized = $"#{hex.ToUpperInvariant()}";
            return true;
        }

        color = TextTones["ice"].Primary;
        normalized = "#F2F7F7";
        return false;
    }

    public static LinearGradientBrush CreateWidgetBackground(string? themeKey, int opacityPercent)
    {
        var brush = CreateMetalBrush(GetTheme(themeKey), false);
        var alpha = (byte)Math.Round(Math.Clamp(opacityPercent, 0, 100) * 255.0 / 100);
        foreach (var stop in brush.GradientStops) stop.Color = WithAlpha(stop.Color, alpha);
        return brush;
    }

    // Broad, stationary reflection bands suggest satin metal without visual noise.
    public static LinearGradientBrush CreateMetalBrush(WidgetThemeDefinition theme, bool soft)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0.12, 0), EndPoint = new Point(0.85, 1) };
        if (theme.Dark)
        {
            brush.GradientStops.Add(new GradientStop(theme.Start, 0));
            brush.GradientStops.Add(new GradientStop(theme.Middle, 0.48));
            brush.GradientStops.Add(new GradientStop(theme.End, 1));
            return brush;
        }
        var levels = soft ? new byte[] { 255, 247, 252, 239, 250, 243, 247 } : new byte[] { 249, 225, 246, 218, 242, 227, 240 };
        var offsets = new[] { 0.0, 0.17, 0.36, 0.50, 0.54, 0.76, 1.0 };
        for (var i = 0; i < levels.Length; i++)
        {
            var tint = i < 3 ? theme.Start : i < 5 ? theme.Middle : theme.End;
            var silver = Color.FromRgb(levels[i], levels[i], (byte)Math.Min(255, levels[i] + 2));
            brush.GradientStops.Add(new GradientStop(Mix(silver, tint, soft ? 0.45 : 0.72), offsets[i]));
        }
        return brush;
    }

    public static LinearGradientBrush CreateMetalEdge(int opacityPercent = 100, bool dark = false)
    {
        var alpha = (byte)Math.Round(Math.Clamp(opacityPercent, 0, 100) * 255.0 / 100);
        var brush = new LinearGradientBrush { StartPoint = new Point(0,0), EndPoint = new Point(0.8,1) };
        var stops = dark
            ? new[] { ("#6E829C", 0.0), ("#314155", 0.46), ("#8EA0B6", 0.52), ("#243140", 1.0) }
            : new[] { ("#FFFFFF", 0.0), ("#97A5B8", 0.30), ("#EEF4FB", 0.48), ("#FFFFFF", 0.52), ("#8B99AC", 1.0) };
        foreach (var (hex, offset) in stops)
            brush.GradientStops.Add(new GradientStop(WithAlpha((Color)ColorConverter.ConvertFromString(hex), alpha), offset));
        return brush;
    }

    private static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte)Math.Round(a.R*(1-amount)+b.R*amount), (byte)Math.Round(a.G*(1-amount)+b.G*amount), (byte)Math.Round(a.B*(1-amount)+b.B*amount));

    public static void ApplyApplicationResources(string? themeKey, string? textKey, string? customTextColor = null)
    {
        if (Application.Current is null)
        {
            return;
        }

        var theme = GetTheme(themeKey);
        var text = GetText(ReadableTextKey(themeKey, textKey, customTextColor), customTextColor);
        var resources = Application.Current.Resources;

        // Rebuilding a dozen-plus brushes on every call is wasted work; skip when the same palette
        // is already applied. The dictionary instance is part of the key so a replaced
        // ResourceDictionary (for example a fresh Application in tests) still gets repopulated.
        var key = $"{theme.Start}|{theme.Middle}|{theme.End}|{theme.Border}|{text.Primary}|{text.Secondary}|{text.Muted}";
        if (ReferenceEquals(_appliedResources.Resources, resources) && string.Equals(_appliedResources.Key, key, StringComparison.Ordinal))
        {
            return;
        }
        _appliedResources = (resources, key);

        resources["AppBackgroundBrush"] = CreateMetalBrush(theme, false);
        resources["MetalEdgeBrush"] = CreateMetalEdge(dark: theme.Dark);
        SetBrush(resources, "MenuSurfaceBrush", theme.Start);
        if (theme.Dark)
        {
            SetBrush(resources, "AccentBrush", Color.FromRgb(143, 180, 214));
            SetBrush(resources, "AccentSoftBrush", theme.Middle);
            SetBrush(resources, "AccentGradientBrush", theme.Middle);
            SetBrush(resources, "SurfaceBrush", theme.Middle);
            SetBrush(resources, "SurfaceStrongBrush", theme.Start);
            SetBrush(resources, "SurfaceSoftBrush", theme.End);
        }
        else
        {
            SetBrush(resources, "AccentBrush", Darken(theme.Border, 0.48));
            SetBrush(resources, "AccentSoftBrush", Mix(Color.FromRgb(228, 235, 243), theme.End, 0.28));
            SetBrush(resources, "AccentGradientBrush", theme.Middle);
            SetBrush(resources, "SurfaceBrush", Mix(Colors.White, theme.Start, 0.35));
            SetBrush(resources, "SurfaceStrongBrush", Color.FromRgb(251, 252, 254));
            SetBrush(resources, "SurfaceSoftBrush", theme.Start);
        }
        SetBrush(resources, "WarningTextBrush", theme.Dark ? Color.FromRgb(255, 180, 180) : Color.FromRgb(139, 0, 0));
        SetBrush(resources, "TextBrush", text.Primary);
        SetBrush(resources, "MutedTextBrush", text.Secondary);
        SetBrush(resources, "BorderBrush", theme.Border);
        SetBrush(resources, "FieldBorderBrush", Darken(theme.Border, 0.75));
    }

    private static void SetBrush(ResourceDictionary resources, string key, Color color)
    {
        if (resources[key] is SolidColorBrush brush && !brush.IsFrozen)
        {
            brush.Color = color;
            return;
        }

        resources[key] = new SolidColorBrush(color);
    }

    private static Color Darken(Color color, double factor)
        => Color.FromRgb(
            (byte)Math.Clamp(color.R * factor, 0, 255),
            (byte)Math.Clamp(color.G * factor, 0, 255),
            (byte)Math.Clamp(color.B * factor, 0, 255));

    private static Color ScaleRgb(Color color, double factor)
        => Color.FromRgb(
            (byte)Math.Clamp(Math.Round(color.R * factor), 0, 255),
            (byte)Math.Clamp(Math.Round(color.G * factor), 0, 255),
            (byte)Math.Clamp(Math.Round(color.B * factor), 0, 255));

    private static Color WithAlpha(Color color, byte alpha)
        => Color.FromArgb(alpha, color.R, color.G, color.B);
}
