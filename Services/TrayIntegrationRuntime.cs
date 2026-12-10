using System.Windows;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    private void CreateTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Text = "Desk Todo",
            Visible = false
        };

        _trayMenu = new Forms.ContextMenuStrip
        {
            Font = new Drawing.Font("Microsoft YaHei UI", 9.5F),
            AutoSize = true
        };
        _trayMenu.Items.Add("打开管理面板", null, (_, _) => RunOnUi(ShowManagementWindow));
        _trayMenu.Items.Add("命令面板 (Ctrl+K)…", null, (_, _) => RunOnUi(() =>
        {
            var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
                ?? (WidgetWindow?.IsVisible == true ? WidgetWindow : ManagementWindow);
            if (owner is null)
            {
                SetWidgetVisibility(true);
                owner = WidgetWindow;
            }
            if (owner is not null) ShowWorkspaceSearch(owner);
        }));
        _trayMenu.Items.Add("显示 / 隐藏悬浮窗", null, (_, _) => RunOnUi(ToggleWidget));
        _trayMenu.Items.Add("＋ 新建待办", null, (_, _) => RunOnUi(CreateTask));
        _trayMenu.Items.Add("＋ 新建便签", null, (_, _) => RunOnUi(CreateNote));
        var focusItem = _trayMenu.Items.Add("暂停专注", null, (_, _) => RunOnUi(ToggleFocusPause));
        var reminderItem = _trayMenu.Items.Add("待处理提醒", null, (_, _) => RunOnUi(() => PresentReminders()));
        _trayMenu.Items.Add(new Forms.ToolStripSeparator());
        _trayMenu.Items.Add("外观与显示…", null, (_, _) => RunOnUi(OpenAppearanceSettings));
        var topmostItem = new Forms.ToolStripMenuItem("始终置顶", null, (_, _) => RunOnUi(ToggleAlwaysOnTop));
        _trayMenu.Items.Add(topmostItem);
        var startupItem = new Forms.ToolStripMenuItem("开机启动", null, (_, _) => RunOnUi(ToggleStartWithWindows));
        _trayMenu.Items.Add(startupItem);
        _trayMenu.Items.Add("备份与恢复…", null, (_, _) => RunOnUi(ShowDataTools));
        var retryItem = _trayMenu.Items.Add("重试保存", null, (_, _) => RunOnUi(() => PersistState()));
        _trayMenu.Items.Add("重置字体与透明度", null, (_, _) => RunOnUi(RestoreReadableAppearance));
        _trayMenu.Items.Add(new Forms.ToolStripSeparator());
        _trayMenu.Items.Add("退出Desk Todo", null, (_, _) => RunOnUi(() => ConfirmAndRequestExit()));
        _trayMenu.Opening += (_, _) =>
        {
            topmostItem.Checked = State.Settings.WidgetAlwaysOnTop;
            startupItem.Checked = State.Settings.StartWithWindows;
            retryItem.Visible = HasUnsavedChanges;
            focusItem.Visible = IsFocusActive;
            if (IsFocusActive)
            {
                var actionText = IsFocusRunning ? "暂停专注" : "继续专注";
                focusItem.Text = $"{actionText}（{FocusDuration.FormatClock(FocusDisplaySeconds)}）";
            }
            reminderItem.Visible = State.ReminderInbox.Count > 0;
            reminderItem.Text = $"待处理提醒（{State.ReminderInbox.Count}）";
            RefreshTrayAppearance();
        };
        _trayIcon.ContextMenuStrip = _trayMenu;
        _trayIcon.DoubleClick += (_, _) => RunOnUi(ShowManagementWindow);
        _trayIcon.BalloonTipClicked += (_, _) => RunOnUi(() => { if (State.ReminderInbox.Count > 0) PresentReminders(); else ShowManagementWindow(); });
        RefreshTrayAppearance(force: true);
        _trayIcon.Visible = true;
    }

    private void UpdateTrayTooltipText()
    {
        if (_trayIcon is null) return;
        string trayText;
        if (IsFocusActive && FocusedTask is { } focused)
        {
            var state = IsFocusRunning ? "专注" : "已暂停";
            trayText = $"{state} {FocusDuration.FormatClock(FocusDisplaySeconds)} · {focused.Title}";
        }
        else
        {
            trayText = $"桌面待办 · {State.Tasks.Count(t => !t.IsDeleted && !t.IsCompleted)} 项未完成";
        }
        _trayIcon.Text = trayText.Length <= 63 ? trayText : trayText[..63];
    }

    private void RefreshTrayAppearance(bool force = false)
    {
        if (_trayIcon is null)
        {
            return;
        }

        UpdateTrayTooltipText();
        var settings = State.Settings;
        var appearanceKey = $"{settings.WidgetTheme}|{settings.WidgetTextColor}|{settings.WidgetCustomTextColor}|{settings.MenuTextColor}|{settings.MenuFontFamily}|{settings.MenuFontSize}|{settings.MenuBold}|{settings.MenuItalic}";
        if (!force && string.Equals(_trayAppearanceKey, appearanceKey, StringComparison.Ordinal))
        {
            return;
        }

        var theme = WidgetThemeCatalog.GetTheme(settings.WidgetTheme);
        var selectedMenu = WidgetThemeCatalog.TryNormalizeTextColor(settings.MenuTextColor, out _, out var selectedMenuColor) ? selectedMenuColor : System.Windows.Media.Color.FromRgb(36, 52, 75);
        var text = new WidgetTextDefinition(selectedMenu, selectedMenu, selectedMenu);
        var icon = AppIconFactory.CreateTrayIcon(theme, text.Primary);
        _trayIcon.Icon = icon;
        _trayAppIcon?.Dispose();
        _trayAppIcon = icon;

        if (_trayMenu is not null)
        {
            var menuColor = WidgetThemeCatalog.TryNormalizeTextColor(settings.MenuTextColor, out _, out var chosen) ? chosen : System.Windows.Media.Color.FromRgb(36, 52, 75);
            AppIconFactory.ApplyTrayMenuTheme(_trayMenu, theme, new(menuColor, menuColor, menuColor));
            var oldFont = _trayMenu.Font;
            _trayMenu.Font = new Drawing.Font(TypographySettings.Family(settings.MenuFontFamily).Source.Split(',')[0], (float)TypographySettings.Size(settings.MenuFontSize),
                (settings.MenuBold ? Drawing.FontStyle.Bold : Drawing.FontStyle.Regular) | (settings.MenuItalic ? Drawing.FontStyle.Italic : Drawing.FontStyle.Regular), Drawing.GraphicsUnit.Pixel);
            if (!ReferenceEquals(oldFont, Forms.Control.DefaultFont)) oldFont.Dispose();
        }

        var windowIcon = AppIconFactory.CreateWindowIcon(theme, text.Primary);
        if (ManagementWindow is not null)
        {
            ManagementWindow.Icon = windowIcon;
        }
        if (WidgetWindow is not null)
        {
            WidgetWindow.Icon = windowIcon;
        }

        _trayAppearanceKey = appearanceKey;
    }

    private void Notify(string title, string message)
    {
        try
        {
            _trayIcon?.ShowBalloonTip(8000, title, message, Forms.ToolTipIcon.Info);
        }
        catch
        {
            // The task remains visible in the widget even when Windows suppresses a balloon notification.
        }
    }
}
