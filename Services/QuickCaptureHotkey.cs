using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace DeskTodoWidget.Services;

internal sealed class QuickCaptureHotkey : IDisposable
{
    private const int Id = 0x4454;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;

    private readonly IntPtr _handle;
    private readonly HwndSource? _source;
    private readonly Action<Action?> _capture;
    public bool Registered { get; }
    public string DisplayName { get; }

    public static readonly (string Key, string Label)[] Presets =
    [
        ("Ctrl+Alt+N", "Ctrl+Alt+N（默认）"),
        ("Ctrl+Shift+N", "Ctrl+Shift+N"),
        ("Alt+Shift+N", "Alt+Shift+N"),
        ("Ctrl+Alt+T", "Ctrl+Alt+T"),
        ("None", "禁用全局快捷键")
    ];

    public QuickCaptureHotkey(IntPtr handle, Action<Action?> capture, string spec = "Ctrl+Alt+N")
    {
        _handle = handle;
        _capture = capture;
        _source = HwndSource.FromHwnd(handle);
        if (!TryParse(spec, out var modifiers, out var virtualKey, out var display))
        {
            DisplayName = string.Empty;
            Registered = false;
            return;
        }

        DisplayName = display;
        Registered = RegisterHotKey(handle, Id, ModNoRepeat | modifiers, virtualKey);
        if (Registered) _source?.AddHook(Hook);
    }

    public static bool TryParse(string? spec, out uint modifiers, out uint virtualKey, out string display)
    {
        modifiers = 0;
        virtualKey = 0;
        display = string.Empty;
        var text = (spec ?? "Ctrl+Alt+N").Trim();
        if (string.IsNullOrEmpty(text) || string.Equals(text, "None", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var keyText = string.Empty;
        foreach (var part in parts)
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
                modifiers |= ModControl;
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                modifiers |= ModAlt;
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                modifiers |= ModShift;
            else
                keyText = part;
        }

        if (modifiers == 0 || keyText.Length != 1)
        {
            return false;
        }

        var ch = char.ToUpperInvariant(keyText[0]);
        if (ch is < 'A' or > 'Z' && ch is < '0' or > '9')
        {
            return false;
        }

        virtualKey = ch;
        var labels = new List<string>(4);
        if ((modifiers & ModControl) != 0) labels.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) labels.Add("Alt");
        if ((modifiers & ModShift) != 0) labels.Add("Shift");
        labels.Add(ch.ToString());
        display = string.Join("+", labels);
        return true;
    }

    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
    {
        if (message == 0x0312 && wparam.ToInt32() == Id)
        {
            handled = true;
            var origin = GetForegroundWindow();
            GetWindowThreadProcessId(origin, out var processId);
            _capture(origin == _handle || processId == 0 ? null : () =>
            {
                // The source may have been closed, and Windows may have recycled its handle.
                GetWindowThreadProcessId(origin, out var current);
                if (current == processId) SetForegroundWindow(origin);
            });
        }
        return IntPtr.Zero;
    }

    public void Dispose() { if (Registered) UnregisterHotKey(_handle, Id); _source?.RemoveHook(Hook); }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
}
