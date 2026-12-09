using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class StickyNoteWindow : Window
{
    private readonly AppRuntime _runtime;
    private readonly StickyNote _note;
    private readonly DispatcherTimer _positionSaveTimer;
    private bool _closingForRuntime;
    private bool _isInitializing = true;

    public StickyNoteWindow(AppRuntime runtime, StickyNote note)
    {
        _runtime = runtime;
        _note = note;
        _positionSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _positionSaveTimer.Tick += (_, _) =>
        {
            _positionSaveTimer.Stop();
            FlushPendingChanges();
        };

        InitializeComponent();
        WorkspaceSearchWindow.Bind(this, runtime);
        BorderResize.Attach(this, FlushPendingChanges);
        _runtime.StateChanged += Runtime_StateChanged;
        RefreshFromNote();
        Loaded += (_, _) =>
        {
            if (_note.HasSavedSize)
            {
                Width = _note.DesktopWidth;
                Height = _note.DesktopHeight;
            }

            DesktopLayout.ClampWindow(this);
            _isInitializing = false;
        };
    }

    public void RefreshFromNote()
    {
        var settings = _runtime.State.Settings;
        WidgetThemeCatalog.ApplyApplicationResources(
            settings.WidgetTheme,
            settings.WidgetTextColor,
            settings.WidgetCustomTextColor);
        TypographySettings.Apply(settings);
        TitleText.Text = _note.Title;
        if (!ContentBox.IsKeyboardFocusWithin)
        {
            ContentBox.Text = _note.Content;
        }
        Topmost = _runtime.ShouldNoteBeTopmost(_note);
        Color noteColor;
        try
        {
            noteColor = (Color)ColorConverter.ConvertFromString(_note.Color)!;
        }
        catch
        {
            noteColor = (Color)ColorConverter.ConvertFromString("#FFF4B8")!;
        }

        var theme = WidgetThemeCatalog.GetTheme(settings.WidgetTheme);
        var background = (LinearGradientBrush)CreateGlassNoteBrush(noteColor, theme);
        var alpha = (byte)Math.Round(settings.BackgroundOpacityPercent * 255.0 / 100);
        foreach (var stop in background.GradientStops) stop.Color = Color.FromArgb(alpha, stop.Color.R, stop.Color.G, stop.Color.B);
        Surface.Background = background;
        Surface.BorderBrush = WidgetThemeCatalog.CreateMetalEdge(settings.BackgroundOpacityPercent);
        HeaderSurface.Background = new SolidColorBrush(Color.FromArgb(24, noteColor.R, noteColor.G, noteColor.B));
        AccentBar.Background = new SolidColorBrush(Color.FromArgb(235, noteColor.R, noteColor.G, noteColor.B));
    }

    private void Runtime_StateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshFromNote);
            return;
        }

        RefreshFromNote();
    }

    private static Brush CreateGlassNoteBrush(Color noteColor, WidgetThemeDefinition theme)
    {
        if (theme.Dark)
        {
            theme = new WidgetThemeDefinition(
                Color.FromRgb(244, 246, 248),
                Color.FromRgb(236, 239, 242),
                Color.FromRgb(228, 232, 236),
                Color.FromRgb(176, 186, 196));
        }

        var brush = WidgetThemeCatalog.CreateMetalBrush(theme, false);
        foreach (var stop in brush.GradientStops) stop.Color = Blend(stop.Color, noteColor, 0.04);
        return brush;
    }

    private static Color Blend(Color basis, Color accent, double accentAmount)
    {
        var amount = Math.Clamp(accentAmount, 0, 1);
        return Color.FromRgb(
            (byte)Math.Clamp(Math.Round(basis.R * (1 - amount) + accent.R * amount), 0, 255),
            (byte)Math.Clamp(Math.Round(basis.G * (1 - amount) + accent.G * amount), 0, 255),
            (byte)Math.Clamp(Math.Round(basis.B * (1 - amount) + accent.B * amount), 0, 255));
    }

    public void CloseForRuntime()
    {
        _closingForRuntime = true;
        Close();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_LocationChanged(object? sender, EventArgs e)
    {
        if (_isInitializing || _runtime.IsExiting)
        {
            return;
        }

        _positionSaveTimer.Stop();
        _positionSaveTimer.Start();
    }

    private void EditButton_Click(object sender, RoutedEventArgs e)
    {
        CommitContent();
        _runtime.EditNote(_note);
    }

    private void HideButton_Click(object sender, RoutedEventArgs e)
    {
        CommitContent();
        _runtime.HideNoteFromDesktop(_note);
    }

    private void ContentBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        _positionSaveTimer.Stop();
        _positionSaveTimer.Start();
    }

    private void ContentBox_LostFocus(object sender, RoutedEventArgs e) => CommitContent();

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isInitializing || _runtime.IsExiting)
        {
            return;
        }

        _positionSaveTimer.Stop();
        _positionSaveTimer.Start();
    }

    public void RepositionToVisibleDesktop() => DesktopLayout.ClampWindow(this);

    public void FlushPendingChanges()
    {
        _positionSaveTimer.Stop();
        if (!_isInitializing)
        {
            _runtime.PersistNoteLayout(_note, Left, Top, Width, Height, ContentBox.Text);
        }
    }

    private void CommitContent()
    {
        if (_isInitializing)
        {
            return;
        }

        _runtime.UpdateNoteContent(_note, ContentBox.Text);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _positionSaveTimer.Stop();
        FlushPendingChanges();
        if (!_closingForRuntime && !_runtime.IsExiting)
        {
            e.Cancel = true;
            _runtime.HideNoteFromDesktop(_note);
            return;
        }

        _runtime.StateChanged -= Runtime_StateChanged;
    }
}

