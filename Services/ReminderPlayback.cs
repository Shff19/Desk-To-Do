using System.Windows.Media;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;
namespace DeskTodoWidget.Services;
public sealed class ReminderPlayback : IDisposable
{
    private MediaPlayer? _player;
    private ReminderAnimationWindow? _window;
    private DispatcherTimer? _stopTimer;
    private DispatcherTimer? _loadTimer;
    public event Action<string>? Failed;
    public static IEnumerable<(string Name,string Source)> Sounds()
    {
        yield return ("系统通知", "system:notification");
        yield return ("系统提示", "system:asterisk");
        yield return ("系统感叹", "system:exclamation");
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Media");
        if(Directory.Exists(folder)) foreach(var file in Directory.EnumerateFiles(folder,"*.wav").OrderBy(Path.GetFileName))
            yield return (Path.GetFileNameWithoutExtension(file),file);
    }
    public static bool ValidSound(string source) => source.StartsWith("system:") || File.Exists(source) || (Uri.TryCreate(source,UriKind.Absolute,out var uri) && (uri.Scheme=="https" || uri.Scheme=="http") && string.IsNullOrEmpty(uri.UserInfo));
    public static string ImportAsset(string source,string dataFile,bool animation)
    {
        var file=new FileInfo(source);var allowed=animation?new[]{".gif",".png",".jpg",".jpeg"}:new[]{".wav",".mp3",".wma",".m4a"};
        if(!allowed.Contains(file.Extension.ToLowerInvariant()) || file.Length>(animation?20:50)*1024*1024) throw new IOException(animation?"请选择 20 MB 以内的 GIF / PNG / JPG。":"请选择 50 MB 以内的 WAV / MP3 / WMA / M4A。");
        var root=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dataFile))!,"reminder-media");Directory.CreateDirectory(root);
        var destination=Path.Combine(root,Guid.NewGuid().ToString("N")+file.Extension.ToLowerInvariant());File.Copy(source,destination);return destination;
    }
    public void Show(ReminderPreferences options,string title)
    {
        Stop();
        if(options.Sound) PlaySound(options);
        if(options.Animation) {
            try { _window=new ReminderAnimationWindow(options,title);_window.Closed+=(_,_)=>Stop();_window.Show(); }
            catch(Exception ex) when(ex is IOException or ArgumentException or FormatException or NotSupportedException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException) { Failed?.Invoke("动画无法打开："+ex.Message); }
        }
    }
    private void PlaySound(ReminderPreferences options)
    {
        var source=options.SoundSource;
        if(source.StartsWith("system:")) {
            var file=Sounds().Where(x=>!x.Source.StartsWith("system:")).FirstOrDefault(x=>Path.GetFileName(x.Source).Equals(source=="system:exclamation"?"Windows Exclamation.wav":source=="system:asterisk"?"Windows Ding.wav":"Windows Notify System Generic.wav",StringComparison.OrdinalIgnoreCase)).Source;
            if(file is null) { System.Media.SystemSounds.Asterisk.Play(); return; } source=file;
        }
        try {
            if(!ValidSound(source)) throw new IOException("声音文件不存在或链接无效。");
            _player=new MediaPlayer { Volume=options.Volume };
            _player.MediaOpened+=(_,_)=>{_loadTimer?.Stop();_stopTimer?.Start();};
            _player.MediaFailed+=(_,e)=>{StopAudio();Failed?.Invoke("声音播放失败，请检查文件或音频直链。"+(e.ErrorException?.Message ?? "未知播放错误"));};
            _player.MediaEnded+=(_,_)=>{if(_player is not null){_player.Position=TimeSpan.Zero;_player.Play();}};
            _stopTimer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(options.SoundSeconds)};_stopTimer.Tick+=(_,_)=>StopAudio();
            _loadTimer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(12)};_loadTimer.Tick+=(_,_)=>{StopAudio();Failed?.Invoke("音频加载超时，请检查网络链接或选择本地声音。");};_loadTimer.Start();
            _player.Open(new Uri(source,UriKind.Absolute));_player.Play();
        } catch(Exception ex) when(ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException) {StopAudio();Failed?.Invoke("声音无法打开："+ex.Message);}
    }
    private void StopAudio(){_stopTimer?.Stop();_loadTimer?.Stop();_player?.Close();_player=null;}
    public void Stop(){StopAudio();var window=_window;_window=null;window?.Close();}
    public void Dispose()=>Stop();
}
