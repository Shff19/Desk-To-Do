namespace DeskTodoWidget.Models;

public sealed class StickyNote : ObservableObject
{
    private string _title = "提醒";
    private string _content = string.Empty;
    private string _color = "#FFF4B8";
    private bool _desktopVisible = true;
    private bool _pinOnTop = true;
    private bool _hasSavedPosition;
    private double _desktopLeft;
    private double _desktopTop;
    private double _desktopWidth;
    private double _desktopHeight;
    private DateTime _createdAt = DateTime.Now;
    private DateTime _updatedAt = DateTime.Now;

    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title
    {
        get => _title;
        set => SetField(ref _title, string.IsNullOrWhiteSpace(value) ? "提醒" : value.Trim());
    }

    public string Content
    {
        get => _content;
        set
        {
            if (SetField(ref _content, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(Preview));
            }
        }
    }

    public string Color
    {
        get => _color;
        set => SetField(ref _color, string.IsNullOrWhiteSpace(value) ? "#FFF4B8" : value.Trim());
    }

    public bool DesktopVisible
    {
        get => _desktopVisible;
        set => SetField(ref _desktopVisible, value);
    }

    public bool PinOnTop
    {
        get => _pinOnTop;
        set => SetField(ref _pinOnTop, value);
    }

    public bool HasSavedPosition
    {
        get => _hasSavedPosition;
        set => SetField(ref _hasSavedPosition, value);
    }

    public double DesktopLeft
    {
        get => _desktopLeft;
        set => SetField(ref _desktopLeft, double.IsFinite(value) ? value : 0);
    }

    public double DesktopTop
    {
        get => _desktopTop;
        set => SetField(ref _desktopTop, double.IsFinite(value) ? value : 0);
    }

    public double DesktopWidth
    {
        get => _desktopWidth;
        set => SetField(ref _desktopWidth, double.IsFinite(value) ? value : 0);
    }

    public double DesktopHeight
    {
        get => _desktopHeight;
        set => SetField(ref _desktopHeight, double.IsFinite(value) ? value : 0);
    }

    public bool HasSavedSize => DesktopWidth >= 210 && DesktopHeight >= 150;

    public DateTime CreatedAt
    {
        get => _createdAt;
        set => SetField(ref _createdAt, value);
    }

    public DateTime UpdatedAt
    {
        get => _updatedAt;
        set => SetField(ref _updatedAt, value);
    }

    public string Preview => string.IsNullOrWhiteSpace(Content)
        ? "（空白便签）"
        : Content.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();

    public StickyNote Clone() => new()
    {
        Id = Id,
        Title = Title,
        Content = Content,
        Color = Color,
        DesktopVisible = DesktopVisible,
        PinOnTop = PinOnTop,
        HasSavedPosition = HasSavedPosition,
        DesktopLeft = DesktopLeft,
        DesktopTop = DesktopTop,
        DesktopWidth = DesktopWidth,
        DesktopHeight = DesktopHeight,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };

    public void CopyFrom(StickyNote other)
    {
        Title = other.Title;
        Content = other.Content;
        Color = other.Color;
        DesktopVisible = other.DesktopVisible;
        PinOnTop = other.PinOnTop;
        HasSavedPosition = other.HasSavedPosition;
        DesktopLeft = other.DesktopLeft;
        DesktopTop = other.DesktopTop;
        DesktopWidth = other.DesktopWidth;
        DesktopHeight = other.DesktopHeight;
        UpdatedAt = DateTime.Now;
        OnPropertyChanged(nameof(Preview));
    }
}
