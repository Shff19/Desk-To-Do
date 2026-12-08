using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace DeskTodoWidget.Services;

internal sealed class QuickCaptureHotkey : IDisposable
{
    private const int Id = 0x4454;
    private readonly IntPtr _handle;
    private readonly HwndSource? _source;
    private readonly Action _capture;
    public bool Registered { get; }
    public QuickCaptureHotkey(IntPtr handle, Action capture)
    {
        _handle = handle; _capture = capture; _source = HwndSource.FromHwnd(handle);
        Registered = RegisterHotKey(handle, Id, 0x4000 | 0x1 | 0x2, 0x4E);
        if (Registered) _source?.AddHook(Hook);
    }
    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
    {
        if (message == 0x0312 && wparam.ToInt32() == Id) { handled = true; _capture(); }
        return IntPtr.Zero;
    }
    public void Dispose() { if (Registered) UnregisterHotKey(_handle, Id); _source?.RemoveHook(Hook); }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
