using System.Text.RegularExpressions;
using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

public static partial class QuickCaptureParser
{
    [GeneratedRegex(@"^(?<next>下)?(?:周|星期)(?<day>[一二三四五六日天])")]
    private static partial Regex WeekdayPattern();

    [GeneratedRegex(@"^(?<month>\d{1,2})月(?<day>\d{1,2})日?")]
    private static partial Regex MonthDayPattern();

    // A time token must be followed by a space so "3个文件" stays part of the title.
    [GeneratedRegex(@"^(?:(?<period>上午|中午|下午|晚上)\s*)?(?<hour>\d{1,2})(?:\s*[:：]\s*(?<minute>\d{2})|\s*点(?:\s*(?<minute2>\d{1,2})\s*分?)?)?(?=\s)")]
    private static partial Regex TimePattern();

    [GeneratedRegex(@"(?:^|\s)(?<tag>#[^\s#!！]+|[!！](?:紧急|高|低|中|urgent|high|low|normal))(?=$|\s)", RegexOptions.IgnoreCase)]
    private static partial Regex MetadataTagPattern();

    public static (string Title, DateTime? DueDate, DateTime? ReminderAt) Parse(string title, DateTime? dueDate, DateTime today)
    {
        var text = title.Trim();
        if (!TrySplit(text, today, out var date, out var clock, out var rest))
        {
            return (text, dueDate, null);
        }

        DateTime? reminder = clock is { } time ? date.Date.Add(time) : null;
        return (rest, date.Date, reminder);
    }

    public static (string Title, DateTime? DueDate, DateTime? ReminderAt, string Project, TodoPriority Priority) ParseFull(
        string title, DateTime? dueDate, string project, DateTime today)
    {
        var raw = title.Trim();
        var resolvedProject = project.Trim();
        var priority = TodoPriority.Normal;
        var matches = MetadataTagPattern().Matches(raw);
        if (matches.Count > 0)
        {
            var stripped = MetadataTagPattern().Replace(raw, " ").Trim();
            if (!string.IsNullOrWhiteSpace(stripped))
            {
                foreach (Match match in matches)
                {
                    var token = match.Groups["tag"].Value;
                    if (token.StartsWith('#') && token.Length > 1 && string.IsNullOrEmpty(resolvedProject))
                    {
                        resolvedProject = token[1..];
                    }
                    else if (token.Length > 1 && (token[0] == '!' || token[0] == '！'))
                    {
                        priority = token[1..].ToLowerInvariant() switch
                        {
                            "紧急" or "urgent" => TodoPriority.Urgent,
                            "高" or "high" => TodoPriority.High,
                            "低" or "low" => TodoPriority.Low,
                            _ => TodoPriority.Normal
                        };
                    }
                }
                raw = stripped;
            }
        }

        var (parsedTitle, parsedDue, parsedReminder) = Parse(raw, dueDate, today);
        return (parsedTitle, parsedDue, parsedReminder, resolvedProject, priority);
    }

    private static bool TrySplit(string text, DateTime today, out DateTime date, out TimeSpan? clock, out string title)
    {
        date = today.Date;
        clock = null;
        title = string.Empty;
        var index = 0;
        var sawDate = TryTakeDate(text, today, ref index, out date);
        SkipSpace(text, ref index);
        if (TryTakeTime(text, ref index, out var time, out var invalid))
        {
            if (invalid)
            {
                return false;
            }

            clock = time;
            SkipSpace(text, ref index);
        }
        else if (!sawDate)
        {
            return false;
        }

        if (index >= text.Length)
        {
            return false;
        }

        title = text[index..].Trim();
        return title.Length > 0;
    }

    private static bool TryTakeDate(string text, DateTime today, ref int index, out DateTime date)
    {
        date = today.Date;
        if (StartsWith(text, index, "今天"))
        {
            index += 2;
            return true;
        }

        if (StartsWith(text, index, "明天"))
        {
            date = today.Date.AddDays(1);
            index += 2;
            return true;
        }

        if (StartsWith(text, index, "后天"))
        {
            date = today.Date.AddDays(2);
            index += 2;
            return true;
        }

        var rest = text[index..];
        var week = WeekdayPattern().Match(rest);
        if (week.Success && TryWeekday(week.Groups["day"].Value[0], out var weekday))
        {
            date = WeekdayOnOrAfter(today.Date, weekday, week.Groups["next"].Success);
            index += week.Length;
            return true;
        }

        var monthDay = MonthDayPattern().Match(rest);
        if (!monthDay.Success
            || !int.TryParse(monthDay.Groups["month"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || !int.TryParse(monthDay.Groups["day"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var day)
            || !TryResolveMonthDay(today.Date, month, day, out date))
        {
            return false;
        }

        index += monthDay.Length;
        return true;
    }

    private static bool TryResolveMonthDay(DateTime today, int month, int day, out DateTime date)
    {
        date = default;
        if (month is < 1 or > 12 || day is < 1 or > 31)
        {
            return false;
        }

        var lastYear = Math.Min(9999, today.Year + 8);
        for (var year = today.Year; year <= lastYear; year++)
        {
            if (day > DateTime.DaysInMonth(year, month))
            {
                continue;
            }

            var candidate = new DateTime(year, month, day);
            if (candidate >= today)
            {
                date = candidate;
                return true;
            }
        }

        return false;
    }

    private static DateTime WeekdayOnOrAfter(DateTime today, DayOfWeek day, bool nextWeek)
    {
        var mondayOffset = ((int)today.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        var monday = today.AddDays(-mondayOffset);
        var delta = ((int)day - (int)DayOfWeek.Monday + 7) % 7;
        var date = monday.AddDays(delta);
        if (nextWeek)
        {
            date = date.AddDays(7);
        }
        else if (date < today)
        {
            date = date.AddDays(7);
        }

        return date;
    }

    private static bool TryWeekday(char name, out DayOfWeek day)
    {
        day = name switch
        {
            '一' => DayOfWeek.Monday,
            '二' => DayOfWeek.Tuesday,
            '三' => DayOfWeek.Wednesday,
            '四' => DayOfWeek.Thursday,
            '五' => DayOfWeek.Friday,
            '六' => DayOfWeek.Saturday,
            '日' or '天' => DayOfWeek.Sunday,
            _ => default
        };
        return name is '一' or '二' or '三' or '四' or '五' or '六' or '日' or '天';
    }

    private static bool TryTakeTime(string text, ref int index, out TimeSpan time, out bool invalid)
    {
        time = default;
        invalid = false;
        if (index >= text.Length)
        {
            return false;
        }

        var match = TimePattern().Match(text[index..]);
        if (!match.Success || !int.TryParse(match.Groups["hour"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var hour))
        {
            return false;
        }

        var period = match.Groups["period"].Value;
        var hasTimeMarker = match.Groups["minute"].Success
            || match.Value.Contains('点')
            || match.Value.Contains(':')
            || match.Value.Contains('：');
        if (string.IsNullOrEmpty(period) && !hasTimeMarker)
        {
            return false;
        }

        var minuteText = match.Groups["minute"].Success ? match.Groups["minute"].Value : match.Groups["minute2"].Value;
        var minute = 0;
        if (!string.IsNullOrEmpty(minuteText) && !int.TryParse(minuteText, NumberStyles.None, CultureInfo.InvariantCulture, out minute))
        {
            invalid = true;
            return true;
        }

        if (!TryNormalizeClock(period, ref hour, minute, out var extraDays))
        {
            invalid = true;
            return true;
        }

        time = new TimeSpan(extraDays, hour, minute, 0);
        index += match.Length;
        return true;
    }

    private static bool TryNormalizeClock(string period, ref int hour, int minute, out int extraDays)
    {
        extraDays = 0;
        if (minute is < 0 or > 59)
        {
            return false;
        }

        if (string.IsNullOrEmpty(period))
        {
            return hour is >= 0 and <= 23;
        }

        if (hour is < 0 or > 12)
        {
            return false;
        }

        if (period == "晚上" && hour == 12)
        {
            hour = 0;
            extraDays = 1;
            return true;
        }

        hour = period switch
        {
            "上午" => hour == 12 ? 0 : hour,
            "中午" => hour == 12 ? 12 : hour >= 11 ? hour : hour + 12,
            "下午" => hour == 12 ? 12 : hour + 12,
            "晚上" => hour + 12,
            _ => hour
        };
        return hour is >= 0 and <= 23;
    }

    private static bool StartsWith(string text, int index, string value)
        => index + value.Length <= text.Length && string.CompareOrdinal(text, index, value, 0, value.Length) == 0;

    private static void SkipSpace(string text, ref int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }
    }
}
