using System.Globalization;
using System.Text;

namespace DeskTodoWidget.JobKernel;

public enum JobStage
{
    Attention,
    InWindow,
    Upcoming,
    LandedEvidence,
    LandedWaiver
}

public sealed record JobLedgerRow(
    Job Job,
    JobStage Stage,
    string StageLabel,
    string AttentionReason,
    IReadOnlyList<string> EffectiveMissing,
    IReadOnlyList<string> EffectiveReceived,
    int EventCount,
    DateTime? LastEventAt,
    string LastEventSummary,
    JobActionKind RecommendedAction,
    string RecommendedActionLabel,
    string LandingProof);

public static class JobLedger
{
    public static IReadOnlyList<JobLedgerRow> Build(IReadOnlyList<Job> jobs, IReadOnlyList<JobEvent> events, DateTime today)
        => Build(jobs, events, [], today, out _);

    public static IReadOnlyList<JobLedgerRow> Build(IReadOnlyList<Job> jobs, IReadOnlyList<JobEvent> events,
        IReadOnlyList<IntakeItem> intake, DateTime today, out ExceptionStripModel strip)
    {
        today = today.Date;
        var byJob = ExceptionStripCalculator.IndexEvents(events);
        strip = ExceptionStripCalculator.BuildIndexed(jobs, byJob, intake, today);
        var exceptionByJob = strip.Rows.ToDictionary(row => row.JobId);
        var rows = new List<JobLedgerRow>();

        foreach (var job in jobs)
        {
            if (job is null) continue;
            var jobEvents = byJob[job.Id].OrderBy(item => item.At).ToList();
            var missing = JobPhase.EffectiveMissingFiles(job, jobEvents);
            var received = JobPhase.EffectiveReceivedFiles(job, jobEvents);
            var landing = JobPhase.LandingEvent(jobEvents, job.Id);
            var last = jobEvents.Count > 0 ? jobEvents[^1] : null;
            var lastSummary = last is null
                ? "无事件"
                : $"{JobText.EventKindLabel(last.Kind)} · {FirstLine(last.Detail)}";

            JobStage stage;
            string stageLabel;
            string reason = "";
            var recommended = JobActionKind.None;
            var landingProof = "";

            if (landing is not null)
            {
                if (landing.Kind == JobEventKind.EvidenceAttached)
                {
                    stage = JobStage.LandedEvidence;
                    stageLabel = "已落地（证据）";
                    landingProof = landing.EvidencePath;
                }
                else
                {
                    stage = JobStage.LandedWaiver;
                    stageLabel = "已落地（弃权）";
                    landingProof = landing.WaiverNote;
                }
            }
            else if (exceptionByJob.TryGetValue(job.Id, out var exRow))
            {
                stage = JobStage.Attention;
                stageLabel = "需处理";
                reason = exRow.Reason;
                recommended = exRow.Action;
            }
            else if (ExceptionStripCalculator.InWindow(job, today))
            {
                stage = JobStage.InWindow;
                stageLabel = "在窗无冲突";
                recommended = JobActionKind.AttachEvidence;
            }
            else
            {
                stage = JobStage.Upcoming;
                stageLabel = "待进窗";
                recommended = JobActionKind.WriteTicket;
            }

            rows.Add(new JobLedgerRow(
                job,
                stage,
                stageLabel,
                reason,
                missing,
                received,
                jobEvents.Count,
                last?.At,
                lastSummary,
                recommended,
                JobText.ActionLabel(recommended),
                landingProof));
        }

        return rows
            .OrderBy(row => StageRank(row.Stage))
            .ThenBy(row => row.Job.WindowEnd ?? DateTime.MaxValue)
            .ThenByDescending(row => row.LastEventAt ?? row.Job.CreatedAt)
            .ToList();
    }

    public static (IReadOnlyList<Job> Collisions, string Report) PreviewReschedule(
        Job job,
        DateTime? proposedStart,
        DateTime? proposedEnd,
        IReadOnlyList<Job> jobs,
        IReadOnlyList<JobEvent> events)
    {
        var collisions = ExceptionStripCalculator.OverlapsForWindow(
            job.Id,
            ExceptionStripCalculator.GroupKey(job),
            proposedStart,
            proposedEnd,
            jobs,
            events);
        return (collisions, JobText.BuildRescheduleProbe(job, proposedStart, proposedEnd, collisions));
    }

    public static string ExportCsv(IReadOnlyList<Job> jobs, IReadOnlyList<JobEvent> events, DateTime today)
    {
        static string Cell(string? value)
        {
            value ??= "";
            var trimmed = value.TrimStart();
            if (trimmed.Length > 0 && (trimmed[0] is '=' or '+' or '-' or '@' || value.StartsWith('\t') || value.StartsWith('\r')))
                value = value[..(value.Length - trimmed.Length)] + "'" + trimmed;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        var ledger = Build(jobs, events, today);
        var builder = new StringBuilder("客户,来源,项目,语对,数量,文件数,窗口起,窗口止,当前阶段,异常说明,待补文件,已收核文件,事件数,落地凭证或弃权,原始来源\r\n");
        foreach (var row in ledger)
        {
            var job = row.Job;
            var fields = new[]
            {
                job.Client,
                job.Source,
                job.Project,
                job.LanguagePair,
                job.VolumeText,
                job.FileCount?.ToString(CultureInfo.InvariantCulture) ?? "",
                job.WindowStart?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
                job.WindowEnd?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
                row.StageLabel,
                row.AttentionReason,
                string.Join("; ", row.EffectiveMissing),
                string.Join("; ", row.EffectiveReceived),
                row.EventCount.ToString(CultureInfo.InvariantCulture),
                row.LandingProof,
                job.Origin
            };
            builder.Append(string.Join(",", fields.Select(Cell))).Append("\r\n");
        }
        return builder.ToString();
    }

    public static string ExportMarkdown(
        IReadOnlyList<Job> jobs,
        IReadOnlyList<JobEvent> events,
        IReadOnlyList<IntakeItem> intake,
        DateTime today)
    {
        today = today.Date;
        var ledger = Build(jobs, events, intake, today, out var strip);
        var pending = intake.Where(item => item is not null && item.Disposition == IntakeDisposition.PendingConfirmation).ToList();
        var unrecognized = intake.Where(item => item is not null && item.Disposition == IntakeDisposition.Unrecognized).ToList();

        var md = new StringBuilder();
        md.Append("# Desk Todo · 作业台账简报（").Append(today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("）\n\n");
        md.Append("> ").Append(strip.Summary).Append("\n\n");

        var attention = ledger.Where(row => row.Stage == JobStage.Attention).ToList();
        md.Append("## 一、需处理作业（").Append(attention.Count.ToString(CultureInfo.InvariantCulture)).Append("）\n\n");
        if (attention.Count == 0) md.Append("- 无偏离窗口或冲突的在途作业。\n\n");
        else
        {
            foreach (var row in attention)
                md.Append("- **").Append(EscapeMd(JobText.Label(row.Job))).Append("** — ").Append(EscapeMd(row.AttentionReason))
                  .Append("（建议下一步：").Append(EscapeMd(row.RecommendedActionLabel)).Append("）\n");
            md.Append('\n');
        }

        var activeClean = ledger.Where(row => row.Stage is JobStage.InWindow or JobStage.Upcoming).ToList();
        md.Append("## 二、在窗及待进窗正常作业（").Append(activeClean.Count.ToString(CultureInfo.InvariantCulture)).Append("）\n\n");
        if (activeClean.Count == 0) md.Append("- 当前无在窗正常作业。\n\n");
        else
        {
            foreach (var row in activeClean)
                md.Append("- [").Append(row.StageLabel).Append("] **").Append(EscapeMd(JobText.Label(row.Job))).Append("** · 窗口 ")
                  .Append(JobText.FormatDay(row.Job.WindowStart)).Append(" ~ ").Append(JobText.FormatDay(row.Job.WindowEnd)).Append('\n');
            md.Append('\n');
        }

        if (pending.Count > 0 || unrecognized.Count > 0)
        {
            md.Append("## 三、进件队列（待确认 ").Append(pending.Count.ToString(CultureInfo.InvariantCulture))
              .Append(" · 待识别 ").Append(unrecognized.Count.ToString(CultureInfo.InvariantCulture)).Append("）\n\n");
            foreach (var item in pending)
                md.Append("- [待确认] ").Append(EscapeMd(item.Origin)).Append(" — ")
                  .Append(EscapeMd(item.Draft is null ? "" : JobText.Label(item.Draft.ToJob(item.Origin, item.ReceivedAt)))).Append('\n');
            foreach (var item in unrecognized)
                md.Append("- [待识别] ").Append(EscapeMd(item.Origin)).Append(" — ").Append(EscapeMd(item.FailureReason)).Append('\n');
            md.Append('\n');
        }

        var landed = ledger.Where(row => row.Stage is JobStage.LandedEvidence or JobStage.LandedWaiver).ToList();
        md.Append("## 四、已落地归档（").Append(landed.Count.ToString(CultureInfo.InvariantCulture)).Append("）\n\n");
        if (landed.Count == 0) md.Append("- 尚无已落地作业。\n");
        else
        {
            foreach (var row in landed)
                md.Append("- [").Append(row.StageLabel).Append("] **").Append(EscapeMd(JobText.Label(row.Job))).Append("** — ")
                  .Append(EscapeMd(row.LandingProof)).Append('\n');
        }
        return md.ToString();
    }

    static int StageRank(JobStage stage) => stage switch
    {
        JobStage.Attention => 0,
        JobStage.InWindow => 1,
        JobStage.Upcoming => 2,
        JobStage.LandedEvidence => 3,
        JobStage.LandedWaiver => 4,
        _ => 5
    };

    static string FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var line = text.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        return line.Length <= 80 ? line : line[..80] + "…";
    }

    static string EscapeMd(string? text)
        => (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
}
