namespace DeskTodoWidget.Models;
public sealed class ReminderPreferences
{
    public bool Enabled { get; set; } = true;
    public bool Sound { get; set; }
    public bool Highlight { get; set; } = true;
    public bool Animation { get; set; }
    public int DueHour { get; set; } = 9;
    public int DueMinute { get; set; }
    public string SoundSource { get; set; } = "system:notification";
    public double Volume { get; set; } = 0.6;
    public int SoundSeconds { get; set; } = 20;
    public string AnimationKind { get; set; } = "panda";
    public string AnimationSource { get; set; } = "";
    public string Motion { get; set; } = "wave";
    public double AnimationScale { get; set; } = 1;
    public double AnimationSpeed { get; set; } = 1;
    public string HighlightColor { get; set; } = "#A51F3D";
    public void Normalize()
    {
        DueHour=Math.Clamp(DueHour,0,23);DueMinute=Math.Clamp(DueMinute,0,59);
        Volume=double.IsFinite(Volume)?Math.Clamp(Volume,0,1):0.6;
        SoundSeconds=Math.Clamp(SoundSeconds,3,120);
        AnimationScale=double.IsFinite(AnimationScale)?Math.Clamp(AnimationScale,0.6,1.4):1;
        AnimationSpeed=double.IsFinite(AnimationSpeed)?Math.Clamp(AnimationSpeed,0.5,2):1;
        SoundSource ??= "system:notification";AnimationKind ??= "panda";AnimationSource ??= "";Motion ??= "wave";HighlightColor ??= "#A51F3D";
    }
    public ReminderPreferences Clone() => (ReminderPreferences)MemberwiseClone();
}
