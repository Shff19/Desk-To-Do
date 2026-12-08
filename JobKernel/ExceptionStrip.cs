namespace DeskTodoWidget.JobKernel;

public sealed record ExceptionRow(Guid JobId, string Title, string Reason, JobActionKind Action, string ActionLabel);

public sealed record ExceptionStripModel(int CleanInWindow, int ConflictCount, int UnconfirmedDue, string Summary, IReadOnlyList<ExceptionRow> Rows);

public static class ExceptionStripCalculator
{
    public static ExceptionStripModel Build(IReadOnlyList<Job> jobs, IReadOnlyList<JobEvent> events, IReadOnlyList<IntakeItem> intake, DateTime today)
    {
        today = today.Date;
        var rows = new List<ExceptionRow>();
        var clean = 0;
        foreach (var job in jobs)
        {
            if (job is null || JobPhase.IsLanded(events, job.Id)) continue;
            var flags = Flags(job, jobs, events, today);
            if (flags == Conflict.None)
            {
                if (InWindow(job, today)) clean++;
                continue;
            }
            var action = Choose(job, events, flags);
            rows.Add(new ExceptionRow(job.Id, JobText.Label(job), Reason(job, jobs, events, flags), action, JobText.ActionLabel(action)));
        }

        var unconfirmed = intake.Count(item => item is not null
            && item.Disposition == IntakeDisposition.PendingConfirmation
            && item.Draft?.WindowEnd is { } end
            && end.Date <= today);
        var summary = Summary(clean, rows.Count, unconfirmed);
        return new ExceptionStripModel(clean, rows.Count, unconfirmed, summary, rows);
    }

    public static IReadOnlyList<Job> ActiveCleanJobs(IReadOnlyList<Job> jobs, IReadOnlyList<JobEvent> events, DateTime today)
    {
        today = today.Date;
        return jobs
            .Where(job => job is not null && !JobPhase.IsLanded(events, job.Id) && Flags(job, jobs, events, today) == Conflict.None && InWindow(job, today))
            .OrderBy(job => job.WindowEnd ?? DateTime.MaxValue)
            .ThenBy(job => job.CreatedAt)
            .ToList();
    }

    public static JobActionKind Choose(Job job, IReadOnlyList<JobEvent> events, DateTime today, IReadOnlyList<Job> jobs)
        => Choose(job, events, Flags(job, jobs, events, today.Date));

    public static IReadOnlyList<Job> Overlaps(Job job, IReadOnlyList<Job> jobs, IReadOnlyList<JobEvent> events)
        => OverlapsForWindow(job.Id, GroupKey(job), job.WindowStart, job.WindowEnd, jobs, events);

    public static IReadOnlyList<Job> OverlapsForWindow(
        Guid excludeJobId,
        string groupKey,
        DateTime? windowStart,
        DateTime? windowEnd,
        IReadOnlyList<Job> jobs,
        IReadOnlyList<JobEvent> events)
    {
        var key = (groupKey ?? "").Trim();
        if (key.Length == 0) return [];
        var normalizedStart = windowStart?.Date;
        var normalizedEnd = windowEnd?.Date;
        if (normalizedStart is { } left && normalizedEnd is { } right && left > right)
        {
            normalizedStart = right;
            normalizedEnd = left;
        }
        return jobs.Where(other => other is not null
            && other.Id != excludeJobId
            && !JobPhase.IsLanded(events, other.Id)
            && string.Equals(GroupKey(other), key, StringComparison.OrdinalIgnoreCase)
            && WindowOverlap(normalizedStart, normalizedEnd, other.WindowStart, other.WindowEnd)).ToList();
    }

    public static string GroupKey(Job job)
    {
        if (!string.IsNullOrWhiteSpace(job.Project)) return job.Project.Trim();
        if (!string.IsNullOrWhiteSpace(job.Client)) return job.Client.Trim();
        if (!string.IsNullOrWhiteSpace(job.Source)) return job.Source.Trim();
        return "";
    }

    static JobActionKind Choose(Job job, IReadOnlyList<JobEvent> events, Conflict flags)
    {
        if (flags.HasFlag(Conflict.Missing)) return JobActionKind.ChaseCopy;
        if (flags.HasFlag(Conflict.WindowMissed) || flags.HasFlag(Conflict.WindowSoon))
        {
            var mine = events.Where(item => item is not null && item.JobId == job.Id).ToList();
            if (!mine.Any(item => item.Kind == JobEventKind.DeliveryChecked)) return JobActionKind.DeliveryCheck;
            if (!mine.Any(item => item.Kind == JobEventKind.TicketWritten)) return JobActionKind.WriteTicket;
            return JobActionKind.AttachEvidence;
        }
        if (flags.HasFlag(Conflict.Overlap)) return JobActionKind.ProbeCollision;
        return JobActionKind.None;
    }

    static string Reason(Job job, IReadOnlyList<Job> jobs, IReadOnlyList<JobEvent> events, Conflict flags)
    {
        if (flags.HasFlag(Conflict.Missing))
        {
            var missing = JobPhase.EffectiveMissingFiles(job, events);
            var names = string.Join("、", missing);
            if (flags.HasFlag(Conflict.WindowMissed)) return "窗口已过，仍缺 " + names;
            if (flags.HasFlag(Conflict.WindowSoon)) return "窗口即将错过，仍缺 " + names;
            return "交付前仍缺 " + names;
        }
        if (flags.HasFlag(Conflict.WindowMissed)) return "窗口已过";
        if (flags.HasFlag(Conflict.WindowSoon)) return "窗口即将错过";
        if (flags.HasFlag(Conflict.Overlap))
        {
            var other = Overlaps(job, jobs, events).FirstOrDefault();
            return other is null ? "和另一单窗口重叠" : "和「" + JobText.Label(other) + "」窗口重叠";
        }
        return "需要处理";
    }

    static string Summary(int clean, int conflicts, int unconfirmed)
    {
        var text = conflicts == 0
            ? $"今日 {clean} 单在窗，无冲突。"
            : clean > 0
                ? $"今日 {clean} 单在窗，无冲突。另有 {conflicts} 条需要处理。"
                : $"{conflicts} 条已偏离窗口或会误点。";
        if (unconfirmed > 0) text += $"另有 {unconfirmed} 条进件过了交付日仍待确认。";
        return text;
    }

    static Conflict Flags(Job job, IReadOnlyList<Job> jobs, IReadOnlyList<JobEvent> events, DateTime today)
    {
        var flags = Conflict.None;
        if (JobPhase.EffectiveMissingFiles(job, events).Count > 0) flags |= Conflict.Missing;
        if (job.WindowEnd is { } end)
        {
            if (end.Date < today) flags |= Conflict.WindowMissed;
            else if (end.Date <= today.AddDays(1)) flags |= Conflict.WindowSoon;
        }
        if (Overlaps(job, jobs, events).Count > 0) flags |= Conflict.Overlap;
        return flags;
    }

    public static bool InWindow(Job job, DateTime today)
    {
        today = today.Date;
        if (job.WindowStart is { } start && start.Date > today) return false;
        if (job.WindowEnd is { } end && end.Date < today) return false;
        return true;
    }

    static bool WindowOverlap(DateTime? leftStartRaw, DateTime? leftEndRaw, DateTime? rightStartRaw, DateTime? rightEndRaw)
    {
        var leftStart = leftStartRaw?.Date ?? DateTime.MinValue.Date;
        var leftEnd = leftEndRaw?.Date ?? DateTime.MaxValue.Date;
        var rightStart = rightStartRaw?.Date ?? DateTime.MinValue.Date;
        var rightEnd = rightEndRaw?.Date ?? DateTime.MaxValue.Date;
        return leftStart <= rightEnd && rightStart <= leftEnd;
    }

    [Flags]
    enum Conflict
    {
        None = 0,
        Missing = 1,
        WindowMissed = 2,
        WindowSoon = 4,
        Overlap = 8
    }
}
