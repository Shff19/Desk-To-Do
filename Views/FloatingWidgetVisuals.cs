using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DeskTodoWidget.Services;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private void ApplyVisualSettings()
    {
        var settings = _runtime.State.Settings;
        var themeKey = WidgetThemeCatalog.ResolveThemeKey(settings.WidgetTheme);
        var visualKey = $"{themeKey}|{settings.WidgetTextColor}|{settings.WidgetCustomTextColor}|{settings.MenuTextColor}|{settings.MenuFontFamily}|{settings.MenuFontSize}|{settings.MenuBold}|{settings.MenuItalic}|{settings.TaskFontFamily}|{settings.TaskFontSize}|{settings.TaskBold}|{settings.TaskItalic}|{settings.BackgroundOpacityPercent}|{settings.ContentOpacityPercent}|{settings.TextOpacityPercent}|{settings.Reminders.HighlightColor}";
        if (string.Equals(_lastVisualAppearanceKey, visualKey, StringComparison.Ordinal))
        {
            Topmost = _runtime.ShouldFloatOnTop;
            return;
        }
        _lastVisualAppearanceKey = visualKey;
        var palette = WidgetThemeCatalog.GetTheme(themeKey);
        var textKey = WidgetThemeCatalog.ReadableTextKey(themeKey, settings.WidgetTextColor, settings.WidgetCustomTextColor);
        var textPalette = WidgetThemeCatalog.GetText(textKey, string.Equals(textKey, "custom", StringComparison.OrdinalIgnoreCase) ? settings.WidgetCustomTextColor : null);
        _runtime.ApplyResourcesIfChanged();
        // Editing appearance should never make its own controls unreadable.
        foreach (var key in new[] { "TextBrush", "MutedTextBrush", "AccentBrush" })
            SettingsPanel.Resources[key] = Application.Current.Resources[key];
        SettingsPanel.Resources["WidgetControlBrush"] = Application.Current.Resources["SurfaceSoftBrush"];
        SettingsPanel.Resources["WidgetControlHoverBrush"] = Application.Current.Resources["AccentSoftBrush"];
        var menuColor = ((SolidColorBrush)Application.Current.Resources["TextBrush"]).Color;

        SetWindowBrush("TextBrush", WithOpacity(menuColor, settings.TextOpacityPercent));
        SetWindowBrush("MutedTextBrush", WithOpacity(menuColor, settings.TextOpacityPercent));
        SetWindowBrush("AccentBrush", WithOpacity(
            ((SolidColorBrush)Application.Current.Resources["AccentBrush"]).Color, settings.TextOpacityPercent));
        SetWindowBrush("WidgetDarkTextBrush", WithOpacity(palette.Dark ? Color.FromRgb(236, 240, 244) : Color.FromRgb(7, 21, 18), settings.TextOpacityPercent));
        SetWindowBrush("TaskTextBrush", WithOpacity(textPalette.Primary, settings.TextOpacityPercent));
        SetWindowBrush("TaskMutedTextBrush", WithOpacity(textPalette.Secondary, settings.TextOpacityPercent));
        SetWindowBrush("DateTextBrush", WithOpacity(menuColor, settings.TextOpacityPercent));
        foreach (var (color, brush) in _textOpacityBrushes)
        {
            brush.Color = WithOpacity(color, settings.TextOpacityPercent);
        }

        var contentOpacity = settings.ContentOpacityPercent;
        var card = palette.Dark ? palette.Middle : Colors.White;
        var field = palette.Dark ? palette.End : Colors.White;
        SetWindowBrush("WidgetPanelBrush", WithOpacity(card, contentOpacity));
        SetWindowBrush("WidgetPanelSoftBrush", WithOpacity(palette.End, contentOpacity));
        SetWindowBrush("WidgetFieldBrush", WithOpacity(field, contentOpacity));
        SetWindowBrush("WidgetControlBrush", WithOpacity(palette.Middle, contentOpacity));
        SetWindowBrush("WidgetControlHoverBrush", WithOpacity(palette.End, contentOpacity));
        SetWindowBrush("WidgetPopupBrush", card);
        SetWindowBrush("WidgetTaskBrush", WithOpacity(card, contentOpacity));
        var dueSurface = palette.Dark ? Color.FromRgb(68, 32, 40) : Color.FromRgb(255, 232, 236);
        var dueColor = WidgetThemeCatalog.TryNormalizeTextColor(settings.Reminders.HighlightColor, out _, out var selected)
            ? selected : Color.FromRgb(165, 31, 61);
        var dueText = TypographySettings.Contrast(dueColor, dueSurface) >= 4.5
            ? dueColor : palette.Dark ? Color.FromRgb(255, 184, 199) : Color.FromRgb(165, 31, 61);
        SetWindowBrush("WidgetDueSurfaceBrush", WithOpacity(dueSurface, contentOpacity));
        SetWindowBrush("WidgetDueBorderBrush", WithOpacity(dueColor, contentOpacity));
        SetWindowBrush("WidgetDueTextBrush", WithOpacity(dueText, settings.TextOpacityPercent));
        SetWindowBrush("WidgetEditorBrush", WithOpacity(field, contentOpacity));
        SetWindowBrush("WidgetBorderBrush", WithOpacity(palette.Border, contentOpacity));
        SetWindowBrush("WidgetHighlightBrush", WithOpacity(palette.End, contentOpacity));
        SetWindowBrush("DateSurfaceBrush", WithOpacity(field, contentOpacity));

        GlassSurface.Background = WidgetThemeCatalog.CreateWidgetBackground(
            themeKey,
            settings.BackgroundOpacityPercent);
        GlassSurface.BorderBrush = WidgetThemeCatalog.CreateMetalEdge(settings.BackgroundOpacityPercent, palette.Dark);
        SetWindowBrush("WidgetSheenBrush", WithOpacity(Colors.White, contentOpacity, 0.80));
        ContentLayer.Opacity = 1;
        Topmost = _runtime.ShouldFloatOnTop;
        ThemedWindows.Refresh();
    }

    private static FrameworkElement CreateThemeChoiceContent(WidgetThemeChoice choice)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new Border
        {
            Width = 46,
            Height = 12,
            Margin = new Thickness(0, 0, 9, 0),
            CornerRadius = new CornerRadius(6),
            BorderBrush = new SolidColorBrush(Color.FromArgb(118, choice.Palette.Border.R, choice.Palette.Border.G, choice.Palette.Border.B)),
            BorderThickness = new Thickness(1),
            Background = new LinearGradientBrush(choice.Palette.Start, choice.Palette.End, 0)
        });
        var label = new TextBlock
        {
            Text = choice.Label,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        panel.Children.Add(label);
        return panel;
    }

    private static FrameworkElement CreateTextChoiceContent(WidgetTextChoice choice)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new Border
        {
            Width = 14,
            Height = 14,
            Margin = new Thickness(0, 0, 9, 0),
            CornerRadius = new CornerRadius(7),
            BorderBrush = new SolidColorBrush(Color.FromArgb(96, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(choice.Palette.Primary)
        });
        var label = new TextBlock
        {
            Text = choice.Label,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        panel.Children.Add(label);
        return panel;
    }

    private void SetWindowBrush(string key, Color color)
    {
        if (Resources[key] is SolidColorBrush brush && !brush.IsFrozen)
        {
            brush.Color = color;
        }
        else
        {
            // WPF styles can freeze brushes; dynamic resource consumers follow the replacement.
            Resources[key] = new SolidColorBrush(color);
        }
    }

    private SolidColorBrush TextOpacityBrush(Color color)
    {
        if (!_textOpacityBrushes.TryGetValue(color, out var brush))
        {
            brush = new SolidColorBrush(WithOpacity(color, _runtime.State.Settings.TextOpacityPercent));
            _textOpacityBrushes.Add(color, brush);
        }
        return brush;
    }

    private static Color WithOpacity(Color color, int opacityPercent, double strength = 1)
    {
        var alpha = (byte)Math.Clamp(
            Math.Round(color.A * Math.Clamp(opacityPercent, 0, 100) / 100.0 * Math.Clamp(strength, 0, 1)),
            0,
            255);
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing) return;
        _runtime.State.Settings.BackgroundOpacityPercent = (int)Math.Round(BackgroundOpacitySlider.Value);
        _runtime.State.Settings.ContentOpacityPercent = (int)Math.Round(ContentOpacitySlider.Value);
        _runtime.State.Settings.TextOpacityPercent = (int)Math.Round(TextOpacitySlider.Value);
        BackgroundOpacityText.Text = $"{_runtime.State.Settings.BackgroundOpacityPercent}%";
        ContentOpacityText.Text = $"{_runtime.State.Settings.ContentOpacityPercent}%";
        TextOpacityText.Text = $"{_runtime.State.Settings.TextOpacityPercent}%";
        ApplyVisualSettings();
    }

    private void OpacitySlider_DragCompleted(object sender, DragCompletedEventArgs e) => _runtime.PersistState();

    private void OpacitySlider_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => _runtime.PersistState();

    private void OpacitySlider_KeyUp(object sender, KeyEventArgs e) => _runtime.PersistState();
}
