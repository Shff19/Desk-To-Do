namespace DeskTodoWidget.JobKernel;

public sealed record ExceptionRow(Guid JobId, string Title, string Reason, JobActionKind Action, string ActionLabel);

public sealed record ExceptionStripModel(int CleanInWindow, int ConflictCount, int UnconfirmedDue, string Summary, IReadOnlyList<ExceptionRow> Rows)
{
    public IReadOnlyList<Job> CleanJobs { get; init; } = [];
}

public static class ExceptionStripCalculator
{
    public static ExceptionStripModel Build(IReadOnlyList<Job> jobs, IReadOnlyList<JobEvent> events, IReadOnlyList<IntakeItem> intake, DateTime today)
        => BuildIndexed(jobs, IndexEvents(events), intake, today);

    internal static ILookup<Guid, JobEvent> IndexEvents(IReadOnlyList<JobEvent> events)
        => events.Where(item => item is not null).ToLookup(item => item.JobId);

    internal static ExceptionStripModel BuildIndexed(IReadOnlyList<Job> jobs, ILookup<Guid, JobEvent> eventsByJob, IReadOnlyList<IntakeItem> intake, DateTime today)
    {
        today = today.Date;
        var rows = new List<ExceptionRow>();
        var clean = new List<Job>();
        // Keep the original order, both for exception rows and the first conflicting peer.
        var active = jobs.Where(job => job is not null && !JobPhase.IsLanded(eventsByJob[job.Id], job.Id)).ToList();
        var groups = active.ToLookup(GroupKey, StringComparer.OrdinalIgnoreCase);
        foreach (var job in active)
        {
            var key = GroupKey(job);
            var peers = key.Length == 0 ? [] : groups[key];
            var (action, reason) = Evaluate(job, eventsByJob[job.Id], today, peers);
            if (action == JobActionKind.None)
            {
                if (InWindow(job, today)) clean.Add(job);
                continue;
            }
            rows.Add(new ExceptionRow(job.Id, JobText.Label(job), reason, action, JobText.ActionLabel(action)));
        }

        var unconfirmed = intake.Count(item => item is not null
            && item.Disposition == IntakeDisposition.PendingConfirmation
            && item.Draft?.WindowEnd is { } end
            && end.Date <= today);
        var summary = Summary(clean.Count, rows.Count, unconfirmed);
        return new ExceptionStripModel(clean.Count, rows.Count, unconfirmed, summary, rows)
        {
            CleanJobs = clean.OrderBy(job => job.WindowEnd ?? DateTime.MaxValue).ThenBy(job => job.CreatedAt).ToList()
        };
    }

    public static IReadOnlyList<Job> ActiveCleanJobs(IReadOnlyList<Job> jobs, IReadOnlyList<JobEvent> events, DateTime today)
        => Build(jobs, events, [], today).CleanJobs;

    public static JobActionKind Choose(Job job, IReadOnlyList<JobEvent> events, DateTime today, IReadOnlyList<Job> jobs)
    {
        var byJob = IndexEvents(events);
        var key = GroupKey(job);
        var peers = jobs.Where(other => other is not null && key.Length > 0
            && string.Equals(GroupKey(other), key, StringComparison.OrdinalIgnoreCase)
            && !JobPhase.IsLanded(byJob[other.Id], other.Id));
        return Evaluate(job, byJob[job.Id], today.Date, peers).Action;
    }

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
        var byJob = IndexEvents(events);
        return jobs.Where(other => other is not null && other.Id != excludeJobId
            && string.Equals(GroupKey(other), key, StringComparison.OrdinalIgnoreCase)
            && WindowOverlap(windowStart, windowEnd, other.WindowStart, other.WindowEnd)
            && !JobPhase.IsLanded(byJob[other.Id], other.Id)).ToList();
    }

    public static string GroupKey(Job job)
    {
        if (!string.IsNullOrWhiteSpace(job.Project)) return job.Project.Trim();
        if (!string.IsNullOrWhiteSpace(job.Client)) return job.Client.Trim();
        if (!string.IsNullOrWhiteSpace(job.Source)) return job.Source.Trim();
        return "";
    }

    static (JobActionKind Action, string Reason) Evaluate(Job job, IEnumerable<JobEvent> mine, DateTime today, IEnumerable<Job> peers)
    {
        var missing = JobPhase.EffectiveMissingFiles(job, mine);
        var daysLeft = (job.WindowEnd?.Date - today)?.Days;
        var urgency = daysLeft switch { < 0 => "窗口已过", <= 1 => "窗口即将错过", _ => "" };
        if (missing.Count > 0)
        {
            var prefix = urgency.Length > 0 ? urgency + "，仍缺 " : "交付前仍缺 ";
            return (JobActionKind.ChaseCopy, prefix + string.Join("、", missing));
        }
        if (urgency.Length > 0)
        {
            if (!mine.Any(item => item.Kind == JobEventKind.DeliveryChecked)) return (JobActionKind.DeliveryCheck, urgency);
            if (!mine.Any(item => item.Kind == JobEventKind.TicketWritten)) return (JobActionKind.WriteTicket, urgency);
            return (JobActionKind.AttachEvidence, urgency);
        }
        var other = peers.FirstOrDefault(peer => peer.Id != job.Id
            && WindowOverlap(job.WindowStart, job.WindowEnd, peer.WindowStart, peer.WindowEnd));
        return other is null
            ? (JobActionKind.None, "")
            : (JobActionKind.ProbeCollision, "和「" + JobText.Label(other) + "」窗口重叠");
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
        if (leftStart > leftEnd) (leftStart, leftEnd) = (leftEnd, leftStart);
        var rightStart = rightStartRaw?.Date ?? DateTime.MinValue.Date;
        var rightEnd = rightEndRaw?.Date ?? DateTime.MaxValue.Date;
        return leftStart <= rightEnd && rightStart <= leftEnd;
    }

}
