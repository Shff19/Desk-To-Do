using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

internal enum CalendarView { Day, Week, Month, Quarter, Year, All }

internal static class CalendarLayout
{
    public static CalendarView Parse(string? value)
        => Enum.TryParse<CalendarView>(value, true, out var view) && Enum.IsDefined(view) ? view : CalendarView.Day;

    public static string Name(CalendarView view) => view switch
    {
        CalendarView.Day => "日", CalendarView.Week => "周", CalendarView.Month => "月",
        CalendarView.Quarter => "季度", CalendarView.Year => "年", _ => "全部"
    };

    // Inclusive bounds keep year 9999 valid and make export and display share one rule.
    public static (DateTime Start, DateTime End) Range(DateTime selected, CalendarView view)
    {
        selected = selected.Date;
        var start = view switch
        {
            CalendarView.Week => selected.AddDays(-((int)selected.DayOfWeek + 6) % 7),
            CalendarView.Month => new DateTime(selected.Year, selected.Month, 1),
            CalendarView.Quarter => new DateTime(selected.Year, (selected.Month - 1) / 3 * 3 + 1, 1),
            CalendarView.Year => new DateTime(selected.Year, 1, 1),
            CalendarView.All => DateTime.MinValue.Date,
            _ => selected
        };
        var end = view switch
        {
            CalendarView.Week => start > DateTime.MaxValue.Date.AddDays(-6) ? DateTime.MaxValue.Date : start.AddDays(6),
            CalendarView.Month => new DateTime(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month)),
            CalendarView.Quarter => new DateTime(start.Year, start.Month + 2, DateTime.DaysInMonth(start.Year, start.Month + 2)),
            CalendarView.Year => new DateTime(start.Year, 12, 31),
            CalendarView.All => DateTime.MaxValue.Date,
            _ => start
        };
        return (start, end);
    }

    public static IEnumerable<TodoTask> Tasks(IEnumerable<TodoTask> tasks, DateTime selected, CalendarView view)
    {
        var (start, end) = Range(selected, view);
        return tasks.Where(task => !task.IsDeleted && (view == CalendarView.All
            || TaskExport.DateOf(task) is { } date && date >= start && date <= end));
    }

    public static string Label(DateTime selected, CalendarView view)
    {
        var (start, end) = Range(selected, view);
        return view switch
        {
            CalendarView.Day => $"{start:yyyy年M月d日}",
            CalendarView.Week => $"{start:yyyy/M/d} – {end:yyyy/M/d}",
            CalendarView.Month => $"{start:yyyy年M月}",
            CalendarView.Quarter => $"{start:yyyy年}第{(start.Month - 1) / 3 + 1}季度",
            CalendarView.Year => $"{start:yyyy年}",
            _ => "全部事项（含无日期）"
        };
    }

    public static DateTime[] Days(DateTime selected, CalendarView view)
    {
        selected = selected.Date;
        if (view == CalendarView.Day) return [selected];
        if (view is CalendarView.Quarter or CalendarView.Year)
        {
            var first = Range(selected, view).Start;
            return Enumerable.Range(0, view == CalendarView.Quarter ? 3 : 12).Select(first.AddMonths).ToArray();
        }
        if (view == CalendarView.All) return [];
        var start = view == CalendarView.Month ? new DateTime(selected.Year, selected.Month, 1) : selected;
        start = start.AddDays(-((int)start.DayOfWeek + 6) % 7);
        return Enumerable.Range(0, Math.Min(view == CalendarView.Month ? 42 : 7, (DateTime.MaxValue.Date - start).Days + 1)).Select(offset => start.AddDays(offset)).ToArray();
    }

    public static DateTime Move(DateTime selected, CalendarView view, int direction)
    {
        try
        {
            return view switch
            {
                CalendarView.Month => selected.AddMonths(direction),
                CalendarView.Quarter => selected.AddMonths(direction * 3),
                CalendarView.Year => selected.AddYears(direction),
                CalendarView.All => selected,
                _ => selected.AddDays(direction * (view == CalendarView.Week ? 7 : 1))
            };
        }
        catch (ArgumentOutOfRangeException) { return selected; }
    }
}
