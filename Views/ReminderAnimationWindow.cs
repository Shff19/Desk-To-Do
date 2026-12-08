using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;
namespace DeskTodoWidget.Views;
public sealed class ReminderAnimationWindow : Window
{
    private DispatcherTimer? _framesTimer;
    public ReminderAnimationWindow(ReminderPreferences options,string title)
    {
        Title="到期提醒 · 点击关闭";Width=300*options.AnimationScale;Height=310*options.AnimationScale;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;Topmost=true;ShowInTaskbar=false;ShowActivated=false;
        var card=new Border { Background=new SolidColorBrush(Color.FromArgb(248,247,250,254)),BorderBrush=new SolidColorBrush(Color.FromRgb(149,168,192)),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(24),Padding=new Thickness(16),Cursor=Cursors.Hand };
        Content=card;var stack=new StackPanel();card.Child=new Viewbox {Child=stack,Stretch=Stretch.Uniform};stack.Width=260;
        FrameworkElement character;
        if(options.AnimationKind=="custom") character=Custom(options.AnimationSource,options.AnimationSpeed);
        else if(options.AnimationKind=="panda") character=Panda(options.AnimationSpeed);
        else character=new TextBlock {Text=options.AnimationKind=="bell"?"🔔":"🌱",FontFamily=new FontFamily("Segoe UI Emoji"),FontSize=120,HorizontalAlignment=HorizontalAlignment.Center};
        character.Height=174;stack.Children.Add(character);
        character.RenderTransformOrigin=new Point(.5,.7);
        if(options.Motion=="bounce") {var t=new TranslateTransform();character.RenderTransform=t;t.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(-8,6,TimeSpan.FromSeconds(.65/options.AnimationSpeed)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});}
        else if(options.Motion=="pulse") {var t=new ScaleTransform(1,1);character.RenderTransform=t;var a=new DoubleAnimation(.92,1.04,TimeSpan.FromSeconds(.8/options.AnimationSpeed)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever};t.BeginAnimation(ScaleTransform.ScaleXProperty,a);t.BeginAnimation(ScaleTransform.ScaleYProperty,a);}
        else {var t=new RotateTransform();character.RenderTransform=t;t.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(-4,4,TimeSpan.FromSeconds(.8/options.AnimationSpeed)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});}
        stack.Children.Add(new TextBlock {Text=title,FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=17,FontWeight=FontWeights.Bold,Foreground=new SolidColorBrush(Color.FromRgb(36,52,75)),TextWrapping=TextWrapping.Wrap,MaxHeight=52,TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Center});
        stack.Children.Add(new TextBlock {Text="点击角色或这里关闭 · 同时停止声音",FontSize=11,Foreground=Brushes.DimGray,Margin=new Thickness(0,10,0,0),TextAlignment=TextAlignment.Center});
        card.MouseLeftButtonUp+=(_,_)=>Close();KeyDown+=(_,e)=>{if(e.Key==Key.Escape)Close();};Closed+=(_,_)=>_framesTimer?.Stop();
        Loaded+=(_,_)=>{var area=DesktopLayout.WorkAreaForWindow(this);Left=area.Right-Width-24;Top=area.Bottom-Height-24;};
    }
    private static Canvas Panda(double speed)
    {
        var canvas=new Canvas {Width=230,Height=174,HorizontalAlignment=HorizontalAlignment.Center};
        void Oval(double x,double y,double w,double h,Brush brush){canvas.Children.Add(new Ellipse{Width=w,Height=h,Fill=brush});Canvas.SetLeft(canvas.Children[^1],x);Canvas.SetTop(canvas.Children[^1],y);}
        var ink=new SolidColorBrush(Color.FromRgb(35,45,58));
        Oval(60,78,105,90,ink);Oval(79,91,67,66,Brushes.White);Oval(52,12,45,43,ink);Oval(142,12,45,43,ink);Oval(59,27,122,105,Brushes.White);
        Oval(76,57,32,39,ink);Oval(133,57,32,39,ink);Oval(86,66,10,12,Brushes.White);Oval(142,66,10,12,Brushes.White);Oval(111,89,19,13,ink);
        Oval(42,126,41,38,ink);Oval(150,130,41,35,ink);
        var hand=new Ellipse {Width=34,Height=66,Fill=ink,RenderTransformOrigin=new Point(.5,.9)};Canvas.SetLeft(hand,174);Canvas.SetTop(hand,63);canvas.Children.Add(hand);
        var rotate=new RotateTransform();hand.RenderTransform=rotate;rotate.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(-28,24,TimeSpan.FromSeconds(.32/speed)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
        return canvas;
    }
    private FrameworkElement Custom(string path,double speed)
    {
        if(!File.Exists(path) || new FileInfo(path).Length>20*1024*1024)throw new IOException("自定义动画文件不存在或超过 20 MB。");
        var image=new Image {Width=230,Height=174,Stretch=Stretch.Uniform};
        if(!path.EndsWith(".gif",StringComparison.OrdinalIgnoreCase)){var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.UriSource=new Uri(path);bitmap.DecodePixelWidth=460;bitmap.EndInit();image.Source=bitmap;return image;}
        using var gif=System.Drawing.Image.FromFile(path);
        if((long)gif.Width*gif.Height>16000000)throw new IOException("动画尺寸过大，请缩小到 4000 × 4000 以内。");
        var dimension=new System.Drawing.Imaging.FrameDimension(gif.FrameDimensionsList[0]);var count=gif.GetFrameCount(dimension);if(count>300)throw new IOException("请选择 300 帧以内的 GIF。");
        var delays=gif.PropertyIdList.Contains(0x5100)?gif.GetPropertyItem(0x5100)?.Value:null;
        var frames=new List<BitmapSource>();var times=new List<double>();
        for(int i=0;i<count;i++){
            gif.SelectActiveFrame(dimension,i);using var scaled=new System.Drawing.Bitmap(460,348);using(var graphics=System.Drawing.Graphics.FromImage(scaled)){graphics.Clear(System.Drawing.Color.Transparent);var ratio=Math.Min(460d/gif.Width,348d/gif.Height);graphics.DrawImage(gif,(float)((460-gif.Width*ratio)/2),(float)((348-gif.Height*ratio)/2),(float)(gif.Width*ratio),(float)(gif.Height*ratio));}
            using var stream=new MemoryStream();scaled.Save(stream,System.Drawing.Imaging.ImageFormat.Png);stream.Position=0;var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();frames.Add(bitmap);times.Add(delays is not null && delays.Length>=(i+1)*4?Math.Max(20,BitConverter.ToInt32(delays,i*4)*10)/speed:100/speed);
        }
        int index=0;image.Source=frames[0];_framesTimer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(times[0])};_framesTimer.Tick+=(_,_)=>{index=(index+1)%frames.Count;image.Source=frames[index];_framesTimer.Interval=TimeSpan.FromMilliseconds(times[index]);};_framesTimer.Start();return image;
    }
}
