using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;
using Microsoft.Win32;
namespace DeskTodoWidget.Views;
public sealed class ReminderSettingsWindow : Window
{
    private readonly ReminderPlayback _preview=new();
    public ReminderSettingsWindow(AppRuntime runtime)
    {
        ThemedWindows.Prepare(this);
        Title="待办到期提醒";Width=590;Height=740;MinWidth=500;MinHeight=460;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty,"AppBackgroundBrush");SetResourceReference(ForegroundProperty,"TextBrush");
        var options=runtime.State.Settings.Reminders.Clone();
        var root=new DockPanel {Margin=new Thickness(22)};Content=root;
        var footer=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        Button Foot(string title,Action action){var b=new Button {Content=title,Margin=new Thickness(4,0,0,0)};b.Click+=(_,_)=>action();footer.Children.Add(b);return b;}
        Foot("停止预览",()=>_preview.Stop());var cancel=Foot("取消",Close);cancel.IsCancel=true;
        var stack=new StackPanel {Margin=new Thickness(0,0,18,8)};root.Children.Add(new ScrollViewer {Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        void Label(string text){stack.Children.Add(new TextBlock {Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)});}
        CheckBox Check(string text,bool value){var b=new CheckBox{Content=text,IsChecked=value,Margin=new Thickness(0,10,0,6)};stack.Children.Add(b);return b;}
        var enabled=Check("按到期日自动提醒",options.Enabled);
        Label("日期型待办在到期日的以下时间提醒；错过时在下次运行补提醒一次。完成的事项不提醒。单独设置的提醒时间仍有效。");
        var timeRow=new WrapPanel();stack.Children.Add(timeRow);var hour=new ComboBox{Width=75,ItemsSource=Enumerable.Range(0,24).Select(x=>x.ToString("00")).ToArray(),SelectedIndex=options.DueHour};var minute=new ComboBox{Width=75,Margin=new Thickness(8,0,0,0),ItemsSource=Enumerable.Range(0,60).Select(x=>x.ToString("00")).ToArray(),SelectedIndex=options.DueMinute};timeRow.Children.Add(hour);timeRow.Children.Add(new TextBlock{Text="时",VerticalAlignment=VerticalAlignment.Center});timeRow.Children.Add(minute);timeRow.Children.Add(new TextBlock{Text="分",VerticalAlignment=VerticalAlignment.Center});
        var sound=Check("① 闹钟声音",options.Sound);Label("可选 Windows 系统声音，导入音乐，或填写可直接播放的 HTTP(S) 音频链接（非音乐网页）。");
        var presets=new ComboBox {MaxDropDownHeight=220};foreach(var choice in ReminderPlayback.Sounds())presets.Items.Add(new ComboBoxItem{Content=choice.Name,Tag=choice.Source});stack.Children.Add(presets);
        var source=new TextBox {Text=options.SoundSource.StartsWith("system:")?"":options.SoundSource,Margin=new Thickness(0,8,0,0),ToolTip="自定义音乐路径或音频直链；留空使用上方选中的声音"};stack.Children.Add(source);presets.SelectionChanged+=(_,_)=>{if(presets.SelectedItem is ComboBoxItem item)source.Text=((string)item.Tag).StartsWith("system:")?"":(string)item.Tag;};
        presets.SelectedItem=presets.Items.OfType<ComboBoxItem>().FirstOrDefault(x=>Equals(x.Tag,options.SoundSource));
        Label("下方可填写自定义音频直链；留空使用上方选中的系统声音。");
        void Button(string title,Action action){var b=new Button{Content=title,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,4)};b.Click+=(_,_)=>action();stack.Children.Add(b);}
        Button("导入音乐…",()=>{var d=new OpenFileDialog{Filter="音频|*.wav;*.mp3;*.wma;*.m4a"};if(d.ShowDialog(this)==true)try{source.Text=ReminderPlayback.ImportAsset(d.FileName,runtime.DataFilePath,false);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){ThemedMessageBox.Show(this,ex.Message,"导入音乐");}});
        Label("音量");var volume=new Slider{Minimum=0,Maximum=100,Value=options.Volume*100,TickFrequency=10};stack.Children.Add(volume);
        Label("最长播放秒数（点击提醒或停止按钮可提前结束）");var duration=new ComboBox{IsEditable=true,Text=options.SoundSeconds.ToString(),ItemsSource=new[]{"5","10","20","30","60","120"},Width=110,HorizontalAlignment=HorizontalAlignment.Left};stack.Children.Add(duration);
        var soundPreview=new Button{Content="试听声音",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,10,0,8)};stack.Children.Add(soundPreview);
        var highlight=Check("② 突出显示到期条目与文字",options.Highlight);Label("到期条目使用清晰的浅红背景和醒目边框，完成或更改期限后恢复。");
        var color=new TextBox{Text=options.HighlightColor,ToolTip="高亮文字颜色 #RRGGBB"};stack.Children.Add(color);
        var animation=Check("③ 屏幕动画（点击关闭）",options.Animation);
        var kinds=new ComboBox();foreach(var pair in new[]{("熊猫挥手","panda"),("铃铛","bell"),("绿芽","sprout"),("自定义 GIF / 图片","custom")}){var item=new ComboBoxItem{Content=pair.Item1,Tag=pair.Item2};kinds.Items.Add(item);if(options.AnimationKind==pair.Item2)kinds.SelectedItem=item;}stack.Children.Add(kinds);
        var asset=new TextBox{Text=options.AnimationSource,Margin=new Thickness(0,8,0,0),ToolTip="自定义 GIF / PNG / JPG 文件"};stack.Children.Add(asset);
        Button("导入动画或图片…",()=>{var d=new OpenFileDialog{Filter="动画或图片|*.gif;*.png;*.jpg;*.jpeg"};if(d.ShowDialog(this)==true)try{asset.Text=ReminderPlayback.ImportAsset(d.FileName,runtime.DataFilePath,true);kinds.SelectedIndex=3;}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){ThemedMessageBox.Show(this,ex.Message,"导入动画");}});
        Label("动作");var motion=new ComboBox();foreach(var pair in new[]{("轻轻摇摆","wave"),("上下跳动","bounce"),("缓慢缩放","pulse")}){var item=new ComboBoxItem{Content=pair.Item1,Tag=pair.Item2};motion.Items.Add(item);if(options.Motion==pair.Item2)motion.SelectedItem=item;}stack.Children.Add(motion);
        Label("动画大小");var scale=new Slider{Minimum=.6,Maximum=1.4,Value=options.AnimationScale,TickFrequency=.1};stack.Children.Add(scale);
        Label("动画速度");var speed=new Slider{Minimum=.5,Maximum=2,Value=options.AnimationSpeed,TickFrequency=.1};stack.Children.Add(speed);
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0)};status.SetResourceReference(TextBlock.ForegroundProperty,"WarningTextBrush");stack.Children.Add(status);_preview.Failed+=message=>status.Text=message;
        string SoundSource()=>string.IsNullOrWhiteSpace(source.Text)?(presets.SelectedItem as ComboBoxItem)?.Tag as string??"system:notification":source.Text.Trim();
        bool Read(){
            if(!int.TryParse(duration.Text,out var seconds)||seconds<3||seconds>120){status.Text="播放时长请输入 3–120 秒。";return false;}
            if(sound.IsChecked==true&&!ReminderPlayback.ValidSound(SoundSource())){status.Text="请选择声音或输入有效的音频直链。";return false;}
            if(!WidgetThemeCatalog.TryNormalizeTextColor(color.Text,out var normalized,out var parsed)){status.Text="高亮颜色请输入 #RRGGBB。";return false;}
            if(highlight.IsChecked==true&&TypographySettings.Contrast(parsed,Color.FromRgb(255,232,236))<4.5){status.Text="高亮文字颜色过浅，请使用较深颜色以保持可读。";return false;}
            var kind=(kinds.SelectedItem as ComboBoxItem)?.Tag as string??"panda";
            if(animation.IsChecked==true&&kind=="custom"&&!File.Exists(asset.Text)){status.Text="请先导入自定义动画或图片。";return false;}
            options.Enabled=enabled.IsChecked==true;options.Sound=sound.IsChecked==true;options.Highlight=highlight.IsChecked==true;options.Animation=animation.IsChecked==true;options.DueHour=hour.SelectedIndex;options.DueMinute=minute.SelectedIndex;options.SoundSource=SoundSource();options.Volume=volume.Value/100;options.SoundSeconds=seconds;options.HighlightColor=normalized;options.AnimationKind=kind;options.AnimationSource=asset.Text;options.Motion=(motion.SelectedItem as ComboBoxItem)?.Tag as string??"wave";options.AnimationScale=scale.Value;options.AnimationSpeed=speed.Value;options.Normalize();status.Text="";return true;
        }
        soundPreview.Click+=(_,_)=>{if(Read()){var test=options.Clone();test.Sound=true;test.Animation=false;_preview.Show(test,"试听声音");}};
        Button("预览动画",()=>{if(Read()){var test=options.Clone();test.Sound=false;test.Animation=true;try{_preview.Show(test,"待办到期啦，记得处理哦");}catch(Exception ex){status.Text=ex.Message;}}});
        Foot("保存设置",()=>{if(Read()){runtime.State.Settings.Reminders=options;runtime.SaveAndRefresh();Close();}});
        Closed+=(_,_)=>_preview.Dispose();Loaded+=(_,_)=>DesktopLayout.FitDialog(this);
    }
}
