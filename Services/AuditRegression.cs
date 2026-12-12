using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal static class AuditRegression
{
    public static void Run(string directory)
    {
        var failures = new List<string>();
        try { CheckImport(directory); } catch (Exception ex) { failures.Add("Import: " + ex); }
        try { CheckTheme(directory); } catch (Exception ex) { failures.Add("Theme: " + ex); }
        if (failures.Count > 0) throw new InvalidOperationException(string.Join("\n", failures));
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("Audit regression: " + message);
    }

    private static void CheckImport(string directory)
    {
        var folder = Path.Combine(directory, "audit-import");
        Directory.CreateDirectory(folder);
        var current = Path.Combine(folder, "current.json");
        var store = new AppDataStore(current);
        using var runtime = new AppRuntime(store, listenForActivation: false);
        runtime.State.Tasks.Add(new TodoTask { Title = "Synthetic current workspace" });
        runtime.PersistState();
        var originalState = runtime.State;
        var bytes = File.ReadAllBytes(current);
        var bad = Path.Combine(folder, "bad.json");
        var confirmCount = 0;
        var notices = new List<string>();
        bool Confirm(AppState _) { confirmCount++; return true; }
        void Notify(string _, string title) => notices.Add(title);
        foreach (var content in new[] { "{", "{}", "{\"schemaVersion\":99,\"tasks\":[]}",
                     "{\"schemaVersion\":4,\"tasks\":[null]}" })
        {
            File.WriteAllText(bad, content);
            var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(x => x).ToArray();
            Check(!runtime.ImportWorkspace(bad, Confirm, Notify), "Invalid import must return false.");
            Check(ReferenceEquals(runtime.State, originalState) && bytes.SequenceEqual(File.ReadAllBytes(current)),
                "Rejected import changed current workspace.");
            Check(files.SequenceEqual(Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(x => x)),
                "Rejected import created a restore/save backup.");
        }
        using (var oversized = File.Create(bad)) oversized.SetLength(20L * 1024 * 1024 + 1);
        Check(!runtime.ImportWorkspace(bad, Confirm, Notify), "Oversized backup must be rejected.");
        Check(confirmCount == 0 && notices.Count == 5 && notices.All(x => x == "导入失败，当前数据已保留"),
            "Invalid backups must notify without reaching confirmation/restore.");
        Check(bytes.SequenceEqual(File.ReadAllBytes(current)) && ReferenceEquals(runtime.State, originalState),
            "Oversized rejection mutated the workspace.");
        var replacement = new AppState();
        replacement.Tasks.Add(new TodoTask { Title = "Synthetic imported workspace" });
        AppDataStore.Export(replacement, bad);
        notices.Clear();
        Check(!runtime.ImportWorkspace(bad, _ => false, Notify), "Cancel must return false.");
        Check(notices.Count == 0 && ReferenceEquals(runtime.State, originalState)
            && bytes.SequenceEqual(File.ReadAllBytes(current)), "Cancel must not save or restore.");
        Check(runtime.ImportWorkspace(bad, Confirm, Notify), "Valid confirmed import must succeed.");
        Check(runtime.State.Tasks.Single().Title == "Synthetic imported workspace" && notices.Single() == "导入完成",
            "Successful import must replace workspace and notify.");
        var backup = Directory.GetFiles(folder, "before-restore-*.json").Single();
        Check(AppDataStore.ReadBackup(backup).Tasks.Single().Title == "Synthetic current workspace",
            "Restore must preserve the original workspace backup.");
        Check(AppDataStore.ReadBackup(current + ".previous.json").Tasks.Single().Title == "Synthetic current workspace",
            "Refreshing the UI after restore must not rotate the previous file a second time.");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static void CheckTheme(string directory)
    {
        var app = Application.Current;
        var shutdown = app.ShutdownMode;
        var main = app.MainWindow;
        var previousSettings = ThemedWindows.Settings;
        var windows = new List<Window>();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        using var runtime = new AppRuntime(new AppDataStore(Path.Combine(directory, "audit-theme.json")), false);
        var settings = runtime.State.Settings;
        settings.WidgetTextColor = "custom";
        settings.WidgetCustomTextColor = "#123456";
        settings.MenuTextColor = "#24344B";
        ThemedWindows.Settings = () => settings;
        try
        {
            foreach (var theme in new[] { "night", "carbon", "ink", "night" })
            {
                settings.WidgetTheme = theme;
                var palette = WidgetThemeCatalog.GetTheme(theme);
                WidgetThemeCatalog.ApplyApplicationResources(theme, settings.WidgetTextColor, settings.WidgetCustomTextColor);
                TypographySettings.Apply(settings);
                Color Resource(string key) => ((SolidColorBrush)app.Resources[key]).Color;
                Check(TypographySettings.Contrast(Resource("TextBrush"), palette.Start) >= 4.5,
                    "Global menu text must be readable after typography updates: " + theme);
                Check(TypographySettings.Contrast(Resource("WarningTextBrush"), palette.Start) >= 4.5,
                    "Warning text must be readable: " + theme);
                var note = new StickyNoteWindow(runtime, new StickyNote { Title = "Synthetic note" });
                windows.Add(note);
                note.RefreshFromNote();
                Check(TypographySettings.Contrast(Resource("TextBrush"), palette.Start) >= 4.5,
                    "Opening/refreshing a note must not darken global text.");
                foreach (var window in new Window[] { new TypographyWindow(runtime), new ReminderSettingsWindow(runtime) })
                {
                    windows.Add(window);
                    window.ShowActivated = false;
                    window.Show();
                    window.UpdateLayout();
                    Check(window.Foreground is SolidColorBrush foreground && foreground.Color == Resource("TextBrush"),
                        "Settings window must follow global foreground.");
                    var textBlocks = Descendants(window).OfType<TextBlock>().ToArray();
                    Check(textBlocks.Any(t => t.Foreground is SolidColorBrush brush && brush.Color == Resource("WarningTextBrush")),
                        "Settings validation text must use the semantic warning brush.");
                    if (window is TypographyWindow)
                        Check(textBlocks.Any(t => t.Text.StartsWith("预览：") && t.Foreground is SolidColorBrush brush
                            && brush.Color == Color.FromRgb(0x12, 0x34, 0x56)), "Preview must retain the chosen custom color.");
                    window.Close();
                }
                note.CloseForRuntime();
                Exception? dialogFailure = null;
                app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var dialog = app.Windows.OfType<Window>().Single(w => w.Title == "Synthetic confirmation");
                    try
                    {
                        var message = Descendants(dialog).OfType<TextBlock>().Single(t => t.Text == "Synthetic confirmation text");
                        Check(message.Foreground is SolidColorBrush brush
                            && TypographySettings.Contrast(brush.Color, palette.Start) >= 4.5,
                            "Confirmation message must remain readable.");
                    }
                    catch (Exception ex) { dialogFailure = ex; }
                    finally { dialog.Close(); }
                }));
                Check(ThemedMessageBox.Show("Synthetic confirmation text", "Synthetic confirmation", MessageBoxButton.YesNo)
                    == MessageBoxResult.No, "Closing confirmation must retain cancel semantics.");
                if (dialogFailure is not null) throw dialogFailure;
                Check(settings.WidgetTextColor == "custom" && settings.WidgetCustomTextColor == "#123456"
                    && settings.MenuTextColor == "#24344B", "Theme fallback must not rewrite saved preferences.");
            }
        }
        finally
        {
            foreach (var window in windows) { if (window is StickyNoteWindow note) note.CloseForRuntime(); else window.Close(); }
            ThemedWindows.Settings = previousSettings;
            app.MainWindow = main;
            app.ShutdownMode = shutdown;
            WidgetThemeCatalog.ApplyApplicationResources("ink", "ice");
        }
    }
}
