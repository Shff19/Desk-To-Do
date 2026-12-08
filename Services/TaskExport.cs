using System.Text;
using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

internal static class TaskExport
{
    internal static DateTime? DateOf(TodoTask task) => (task.DueDate ?? task.StartDate ?? task.ReminderAt)?.Date;
    internal static string Csv(IEnumerable<TodoTask> tasks)
    {
        static string Cell(string? value)
        {
            value ??= "";
            // 表格公式注入防护：若首个非空白字符为 = + - @（或存在制表符/回车前导），则在触发字符前插入
            // 撇号使其被表格软件当作纯文本，同时保留原有的前导空白。
            var trimmed = value.TrimStart();
            if (trimmed.Length > 0 && (trimmed[0] is '=' or '+' or '-' or '@' || value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n')))
                value = value[..(value.Length - trimmed.Length)] + "'" + trimmed;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        var output = new StringBuilder("标题,项目,类别,开始日期,截止日期,状态,进度,备注\r\n");
        foreach (var task in tasks.Where(t => !t.IsDeleted))
            output.AppendLine(string.Join(",", new[] { task.Title, task.Project, task.Category, task.StartDate?.ToString("yyyy-MM-dd"), task.DueDate?.ToString("yyyy-MM-dd"), task.StatusText, task.Progress + "%", task.Notes }.Select(Cell)));
        return output.ToString();
    }
    internal static string Calendar(IEnumerable<TodoTask> tasks)
    {
        static string Escape(string? s) => (s ?? "").Replace("\\", "\\\\").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\\n").Replace(";", "\\;").Replace(",", "\\,");
        var lines = new List<string> { "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//DeskTodoWidget//Tasks//ZH", "CALSCALE:GREGORIAN" };
        foreach (var task in tasks.Where(t => !t.IsDeleted && DateOf(t).HasValue))
        {
            var date = DateOf(task)!.Value;
            // RFC 5545: a DATE event without DTEND/DURATION lasts one day. Use
            // that default at the upper boundary; DTEND == DTSTART is invalid.
            lines.AddRange(new[] { "BEGIN:VEVENT", $"UID:{task.Id:N}@desktodowidget.local", $"DTSTAMP:{DateTime.UtcNow:yyyyMMdd'T'HHmmss'Z'}", $"DTSTART;VALUE=DATE:{date:yyyyMMdd}" });
            if (date < DateTime.MaxValue.Date) lines.Add($"DTEND;VALUE=DATE:{date.AddDays(1):yyyyMMdd}");
            lines.AddRange(new[] { "SUMMARY:" + Escape(task.Title), "DESCRIPTION:" + Escape($"项目：{task.Project}\n类别：{task.Category}\n状态：{task.StatusText} · {task.Progress}%\n{task.Notes}"), "END:VEVENT" });
        }
        lines.Add("END:VCALENDAR");
        var output = new StringBuilder();
        foreach (var line in lines)
        {
            var bytes = 0;
            foreach (var rune in line.EnumerateRunes())
            {
                if (bytes + rune.Utf8SequenceLength > 75) { output.Append("\r\n "); bytes = 1; }
                output.Append(rune.ToString()); bytes += rune.Utf8SequenceLength;
            }
            output.Append("\r\n");
        }
        return output.ToString();
    }
}
