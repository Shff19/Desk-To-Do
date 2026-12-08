using System.Windows;
using System.Text;
using Microsoft.Win32;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;
public sealed partial class AppRuntime
{
    public void ShowTaskCalendar()
    {
        SetWidgetVisibility(true);
        WidgetWindow?.ShowCalendarMode();
        WidgetWindow?.Activate();
    }
    public void ExportTasks(Window? owner = null)
        => ExportTaskSelection(owner, State.Tasks.Where(t => !t.IsDeleted).ToArray(), "全部事项");

    internal void ChooseCalendarExport(Window owner, DateTime date, CalendarView view)
    {
        var dialog = new CalendarExportWindow(this, date, view) { Owner = owner, Topmost = owner.Topmost };
        if (dialog.ShowDialog() == true && dialog.CanExport) ExportTaskSelection(owner, dialog.SelectedTasks, dialog.SelectedScope);
    }

    private void ExportTaskSelection(Window? owner, TodoTask[] tasks, string scope)
    {
        var safeScope = string.Concat(scope.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
        var picker = new SaveFileDialog { Title = $"导出 · {scope} · {tasks.Length} 项（不含回收站）", FileName = "待办事项-" + safeScope, Filter = "Excel 可打开的表格 (*.csv)|*.csv|日历文件 (*.ics)|*.ics", AddExtension = true };
        if (picker.ShowDialog(owner) != true) return;
        try
        {
            var calendar = picker.FilterIndex == 2;
            var content = calendar ? TaskExport.Calendar(tasks) : TaskExport.Csv(tasks);
            File.WriteAllText(picker.FileName, content, new UTF8Encoding(!calendar));
            var count = calendar ? tasks.Count(t => TaskExport.DateOf(t).HasValue) : tasks.Length;
            ThemedMessageBox.Show(owner, $"已导出 {scope}，共 {count} 项。\n" + (calendar ? "可导入 Outlook 等日历应用；无日期事项不包含在 ICS 中。" : "可用 Excel 打开，包含此范围内已完成及未完成事项。"), "导出完成");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { ThemedMessageBox.Show(owner, "无法导出：" + ex.Message, "导出失败"); }
    }
}
