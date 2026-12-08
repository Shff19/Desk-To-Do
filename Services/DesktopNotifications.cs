using System.Runtime.InteropServices;
using Microsoft.Toolkit.Uwp.Notifications;

namespace DeskTodoWidget.Services;

/// <summary>
/// Shows reminder toasts in Windows Notification Center for this unpackaged app.
/// A failed toast falls back to the tray balloon; task data never leaves the machine.
/// </summary>
internal static class DesktopNotifications
{
    private static bool _listening;
    private static Action<string>? _handler;
    private static string? _pending;

    public static void Listen(Action<string> handler)
    {
        _handler = handler;
        if (!_listening)
        {
            _listening = true;
            ToastNotificationManagerCompat.OnActivated += activated => Deliver(activated.Argument);
        }

        if (_pending is null)
        {
            return;
        }

        var pending = _pending;
        _pending = null;
        handler(pending);
    }

    public static bool TryShow(IReadOnlyList<(string Title, Guid Id)> tasks)
    {
        if (tasks.Count == 0)
        {
            return false;
        }

        try
        {
            var shown = 0;
            foreach (var task in tasks)
            {
                if (shown == 3)
                {
                    break;
                }

                var title = task.Title.Length > 120 ? task.Title[..120] : task.Title;
                var id = task.Id.ToString("D");
                new ToastContentBuilder()
                    .AddArgument("action", "open")
                    .AddArgument("id", id)
                    .AddText("待办提醒")
                    .AddText(title)
                    .AddButton(new ToastButton()
                        .SetContent("完成")
                        .AddArgument("action", "complete")
                        .AddArgument("id", id))
                    .AddButton(new ToastButton()
                        .SetContent("1 小时后")
                        .AddArgument("action", "hour")
                        .AddArgument("id", id))
                    .AddButton(new ToastButton()
                        .SetContent("明天早上")
                        .AddArgument("action", "morning")
                        .AddArgument("id", id))
                    .Show();
                shown++;
            }

            return shown > 0;
        }
        catch (Exception exception) when (exception is InvalidOperationException or COMException or EntryPointNotFoundException or FileNotFoundException or TypeLoadException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static void Deliver(string argument)
    {
        if (_handler is null)
        {
            _pending = argument;
            return;
        }

        _handler(argument);
    }
}
