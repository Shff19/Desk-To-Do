using System.Windows;
using DeskTodoWidget.Models;
using Microsoft.Win32;
using DeskTodoWidget.Services;
using System.Windows.Controls;

namespace DeskTodoWidget.Views;

public partial class ShortcutEditorWindow : Window
{
    private readonly QuickShortcut _workingCopy;

    public ShortcutEditorWindow(QuickShortcut? shortcut)
    {
        _workingCopy = shortcut?.Clone() ?? new QuickShortcut();
        InitializeComponent();
        ThemedWindows.Prepare(this);
        Loaded += (_,_) => DeskTodoWidget.Services.DesktopLayout.FitDialog(this);
        EditorTitleText.Text = shortcut is null ? "添加快捷启动" : "编辑快捷启动";
        NameBox.Text = _workingCopy.Name;
        foreach (var icon in ShortcutIcons.Presets) {
            var choice = new Button { Content = ShortcutIcons.Create(icon), Width = 40, Height = 40, Padding = new Thickness(0), Margin = new Thickness(2), ToolTip = icon };
            choice.Click += (_,_) => { IconBox.Text = icon; _workingCopy.Icon = icon; IconPreview.Content = ShortcutIcons.Create(icon, 28); };
            IconChoices.Children.Add(choice);
        }
        IconBox.Text = _workingCopy.Icon.StartsWith("data:image/") ? "" : _workingCopy.Icon;
        IconPreview.Content = ShortcutIcons.Create(_workingCopy.Icon, 28);
        TargetBox.Text = _workingCopy.Target;
        NameBox.Focus();
    }

    public QuickShortcut? Result { get; private set; }

    private void IconBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IconPreview is not null && !string.IsNullOrWhiteSpace(IconBox.Text)) IconPreview.Content = ShortcutIcons.Create(IconBox.Text, 28);
    }
    private void UploadIcon_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "选择快捷项图标", Filter = "图片|*.png;*.jpg;*.jpeg;*.ico;*.bmp", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try { var icon = ShortcutIcons.Import(dialog.FileName); IconBox.Text = ""; _workingCopy.Icon = icon; IconPreview.Content = ShortcutIcons.Create(icon, 28); }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException or System.IO.FileFormatException) { ThemedMessageBox.Show(this,"无法读取此图片：" + error.Message,"图标上传"); }
    }

    private void Shortcut_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private void Shortcut_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
        if (paths.Length != 1) { ThemedMessageBox.Show(this,"请每次拖入一个桌面图标，保存后可以继续添加。","添加快捷启动"); return; }
        ImportShortcutPath(paths[0]);
    }
    public void ImportShortcutPath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        TargetBox.Text = path;
        NameBox.Text = Directory.Exists(path) ? Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)) : Path.GetFileNameWithoutExtension(path);
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is not null) {
                using var bitmap=icon.ToBitmap(); using var stream=new MemoryStream();
                bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                _workingCopy.Icon="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());
                IconBox.Text=""; IconPreview.Content=ShortcutIcons.Create(_workingCopy.Icon,28);
            }
        }
        catch (Exception error) when(error is ArgumentException or IOException or System.ComponentModel.Win32Exception) { }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择应用程序或文件",
            Filter = "应用程序和快捷方式|*.exe;*.lnk;*.bat;*.cmd;*.url|所有文件|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            ImportShortcutPath(dialog.FileName);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var target = TargetBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(target))
        {
            ThemedMessageBox.Show("请填写名称和网址或文件路径。", "快捷启动", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!ShortcutTarget.TryNormalize(target, out target))
        { ThemedMessageBox.Show(this, "请输入有效网址、应用协议或已存在的文件 / 文件夹路径。", "快捷启动"); TargetBox.Focus(); return; }

        _workingCopy.Name = name;
        if (!string.IsNullOrWhiteSpace(IconBox.Text)) _workingCopy.Icon = IconBox.Text.Trim();
        _workingCopy.Target = target;
        Result = _workingCopy;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择快捷启动文件夹" };
        if (dialog.ShowDialog(this) == true) ImportShortcutPath(dialog.FolderName);
    }
}
