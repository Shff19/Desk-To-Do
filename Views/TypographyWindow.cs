using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskTodoWidget.Services;
using Forms = System.Windows.Forms;
namespace DeskTodoWidget.Views;

public sealed class TypographyWindow : Window
{
    private sealed record Fields(ComboBox Font, ComboBox Size, CheckBox Bold, CheckBox Italic, TextBox Color);
    public TypographyWindow(AppRuntime runtime)
    {
        ThemedWindows.Prepare(this);
        SetResourceReference(ForegroundProperty, "TextBrush");
        Title = "菜单与待办字体"; Width = 540; Height = 690; MinWidth = 450; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Loaded += (_,_) => DesktopLayout.FitDialog(this);
        SetResourceReference(BackgroundProperty,"AppBackgroundBrush");
        var root = new DockPanel { Margin = new Thickness(22) }; Content = root;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,16,0,0) };
        DockPanel.SetDock(buttons,Dock.Bottom); root.Children.Add(buttons);
        var cancel = new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0,0,8,0) }; cancel.Click += (_,_)=>Close();buttons.Children.Add(cancel);
        var save = new Button { Content = "应用并保存", IsDefault = true }; buttons.Children.Add(save);
        var stack = new StackPanel { Margin = new Thickness(0,0,16,8) }; root.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var s = runtime.State.Settings;
        var menu = Group(stack,"菜单、选项与编辑框",s.MenuFontFamily,s.MenuFontSize,s.MenuBold,s.MenuItalic,s.MenuTextColor);
        var taskColor = WidgetThemeCatalog.GetText(s.WidgetTextColor,s.WidgetCustomTextColor).Primary;
        var originalTaskColor = $"#{taskColor.R:X2}{taskColor.G:X2}{taskColor.B:X2}";
        var task = Group(stack,"待办列表内容",s.TaskFontFamily,s.TaskFontSize,s.TaskBold,s.TaskItalic,$"#{taskColor.R:X2}{taskColor.G:X2}{taskColor.B:X2}");
        stack.Children.Add(new TextBlock { Text="可选择已安装字体，或输入字体名称。中英文混排可用逗号指定备用字体；未安装的字体由系统回退。", TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,0) });
        save.Click += (_,_) => {
            if (!WidgetThemeCatalog.TryNormalizeTextColor(menu.Color.Text,out var mc,out _) || !WidgetThemeCatalog.TryNormalizeTextColor(task.Color.Text,out var tc,out _) || !double.TryParse(menu.Size.Text,out var ms) || !double.TryParse(task.Size.Text,out var ts) || !double.IsFinite(ms) || !double.IsFinite(ts) || ms<10 || ms>24 || ts<10 || ts>24) { ThemedMessageBox.Show(this,"请输入 #RRGGBB 颜色及 10–24 的字号。","字体设置"); return; }
            s.MenuFontFamily=menu.Font.Text; s.MenuFontSize=ms;s.MenuBold=menu.Bold.IsChecked==true;s.MenuItalic=menu.Italic.IsChecked==true;s.MenuTextColor=mc;
            s.TaskFontFamily=task.Font.Text;s.TaskFontSize=ts;s.TaskBold=task.Bold.IsChecked==true;s.TaskItalic=task.Italic.IsChecked==true;if (!string.Equals(tc,originalTaskColor,StringComparison.OrdinalIgnoreCase)) { s.WidgetTextColor="custom";s.WidgetCustomTextColor=tc; }
            runtime.SaveAndRefresh(); Close();
        };
    }
    private static Fields Group(Panel parent,string title,string font,double size,bool bold,bool italic,string color)
    {
        var stack=new StackPanel { Margin=new Thickness(0,0,0,18) };parent.Children.Add(stack);
        stack.Children.Add(new TextBlock { Text=title,FontSize=17,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,10) });
        var fonts=new ComboBox { IsEditable=true,MinHeight=40,Text=font,MaxDropDownHeight=250 };
        foreach(var name in new[]{"Microsoft YaHei UI","Microsoft YaHei","SimSun","SimHei","KaiTi","DengXian","Segoe UI","Arial","Calibri","Consolas","Times New Roman"}.Concat(Fonts.SystemFontFamilies.Select(f=>f.Source).OrderBy(x=>x)).Distinct())fonts.Items.Add(name);
        stack.Children.Add(fonts);
        var line=new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,8) };stack.Children.Add(line);
        var sizes=new ComboBox { IsEditable=true,Width=86,Text=size.ToString(),MinHeight=40 };foreach(var n in new[]{10,11,12,13,14,16,18,20,22,24})sizes.Items.Add(n.ToString());line.Children.Add(sizes);
        var b=new CheckBox {Content="加粗 B",IsChecked=bold,Margin=new Thickness(14,0,10,0),VerticalAlignment=VerticalAlignment.Center};line.Children.Add(b);
        var i=new CheckBox {Content="斜体 I",IsChecked=italic,VerticalAlignment=VerticalAlignment.Center};line.Children.Add(i);
        var row=new DockPanel();stack.Children.Add(row);
        var choose=new Button { Content="选择颜色…",Margin=new Thickness(8,0,0,0) };DockPanel.SetDock(choose,Dock.Right);row.Children.Add(choose);
        var box=new TextBox { Text=color,MinHeight=40 };row.Children.Add(box);
        var preview=new TextBlock { Text="预览：今日待办 · To do list 2026",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0) };stack.Children.Add(preview);
        var warning=new TextBlock { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,5,0,0) };warning.SetResourceReference(TextBlock.ForegroundProperty,"WarningTextBrush");stack.Children.Add(warning);
        var reset=new Button { Content="恢复此组默认值", HorizontalAlignment=HorizontalAlignment.Left, Margin=new Thickness(0,8,0,0) };stack.Children.Add(reset);
        reset.Click+=(_,_)=>{fonts.Text="Microsoft YaHei UI";sizes.Text=title.Contains("待办列表")?"14":"12";b.IsChecked=title.Contains("待办列表");i.IsChecked=false;box.Text="#24344B";};
        void Update() { preview.FontFamily=TypographySettings.Family(fonts.Text);if(double.TryParse(sizes.Text,out var n))preview.FontSize=TypographySettings.Size(n);preview.FontWeight=b.IsChecked==true?FontWeights.Bold:FontWeights.Normal;preview.FontStyle=i.IsChecked==true?FontStyles.Italic:FontStyles.Normal;if(WidgetThemeCatalog.TryNormalizeTextColor(box.Text,out _,out var c)){preview.Foreground=new SolidColorBrush(c);warning.Text=TypographySettings.Contrast(c,Color.FromRgb(248,250,252))<4.5?"此颜色在浅色背景上对比度偏低。透明度较低时还会受桌面背景影响。":"";} }
        choose.Click+=(_,_)=>{using var dialog=new Forms.ColorDialog { FullOpen=true };if(WidgetThemeCatalog.TryNormalizeTextColor(box.Text,out _,out var c))dialog.Color=System.Drawing.Color.FromArgb(c.R,c.G,c.B);if(dialog.ShowDialog()==Forms.DialogResult.OK)box.Text=$"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";};
        fonts.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>Update()));sizes.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>Update()));box.TextChanged+=(_,_)=>Update();b.Click+=(_,_)=>Update();i.Click+=(_,_)=>Update();Update();
        return new(fonts,sizes,b,i,box);
    }
}

