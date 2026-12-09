namespace DeskTodoWidget.JobKernel;

public static class JobWorkflow
{
    public static void Normalize(List<Job> jobs, List<JobEvent> events, List<IntakeItem> intake)
    {
        jobs.RemoveAll(item => item is null);
        events.RemoveAll(item => item is null);
        intake.RemoveAll(item => item is null);
        foreach (var job in jobs) job.Normalize();
        foreach (var item in events) item.Normalize();
        foreach (var item in intake) item.Normalize();
    }

    public static IReadOnlyList<IntakeItem> Ingest(List<IntakeItem> intake, string path, DateTime now)
    {
        TicketParse parsed;
        try
        {
            parsed = JobTicketParser.ParsePath(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            parsed = new TicketParse([], "文件读不出来。没有写成待办。", Path.GetFileName(path));
        }

        return RecordParsedIntake(intake, parsed, path, now);
    }

    public static IReadOnlyList<IntakeItem> IngestText(List<IntakeItem> intake, string? text, string origin, DateTime now)
    {
        var sourceOrigin = string.IsNullOrWhiteSpace(origin) ? "剪贴板" : origin.Trim();
        var parsed = JobTicketParser.ParseText(text, sourceOrigin);
        var reason = parsed.FailureReason;
        if (parsed.Drafts.Count == 0 && (string.IsNullOrWhiteSpace(reason) || !reason.Contains("未写入个人待办", StringComparison.Ordinal)))
        {
            reason = string.IsNullOrWhiteSpace(reason)
                ? "没有识别成作业条。未写入个人待办。"
                : reason.TrimEnd('。') + "。未写入个人待办。";
            parsed = parsed with { FailureReason = reason };
        }
        return RecordParsedIntake(intake, parsed, sourceOrigin, now);
    }

    public static bool TryCorrectIntake(List<IntakeItem> intake, Guid id, string text, out string error)
    {
        var index = intake.FindIndex(item => item.Id == id && item.Disposition == IntakeDisposition.Unrecognized);
        if (index < 0)
        {
            error = "这条进件已处理，请关闭修正窗口。";
            return false;
        }
        // The corrected text may be a key/value ticket even if the original file was a CSV.
        var parsed = JobTicketParser.ParseText(text, "");
        if (parsed.Drafts.Count == 0)
        {
            error = parsed.FailureReason ?? "仍未识别，请补上客户、语对或窗口后重试。";
            return false;
        }
        var original = intake[index];
        var pending = new List<IntakeItem>();
        RecordParsedIntake(pending, parsed, original.Origin, original.ReceivedAt);
        original.Draft = pending[0].Draft;
        original.Excerpt = parsed.Excerpt;
        original.FailureReason = "";
        original.Disposition = IntakeDisposition.PendingConfirmation;
        intake.InsertRange(index + 1, pending.Skip(1));
        error = "";
        return true;
    }

    static IReadOnlyList<IntakeItem> RecordParsedIntake(List<IntakeItem> intake, TicketParse parsed, string origin, DateTime now)
    {
        var created = new List<IntakeItem>();
        if (parsed.Drafts.Count == 0)
        {
            var failed = new IntakeItem
            {
                Disposition = IntakeDisposition.Unrecognized,
                Origin = origin,
                Excerpt = parsed.Excerpt,
                FailureReason = parsed.FailureReason ?? "没有识别成作业条。未写入个人待办。",
                ReceivedAt = now
            };
            intake.Add(failed);
            created.Add(failed);
            return created;
        }

        foreach (var draft in parsed.Drafts)
        {
            var item = new IntakeItem
            {
                Disposition = IntakeDisposition.PendingConfirmation,
                Origin = origin,
                Excerpt = parsed.Excerpt,
                Draft = draft,
                ReceivedAt = now
            };
            intake.Add(item);
            created.Add(item);
        }
        return created;
    }

    public static Job Confirm(List<Job> jobs, List<JobEvent> events, List<IntakeItem> intake, Guid intakeId, DateTime now, JobDraft? updatedDraft = null)
    {
        var item = intake.Single(candidate => candidate.Id == intakeId);
        if (item.Disposition != IntakeDisposition.PendingConfirmation || item.Draft is null)
            throw new InvalidOperationException("只有解析成功的进件可以确认。");
        var effectiveDraft = updatedDraft is null ? item.Draft : updatedDraft.Clone();
        if (!effectiveDraft.HasSignal)
            throw new InvalidOperationException("只有包含有效作业要素的进件可以确认。");
        if (updatedDraft is not null)
            item.Draft = effectiveDraft;
        var job = effectiveDraft.ToJob(item.Origin, now);
        jobs.Add(job);
        events.Add(new JobEvent
        {
            JobId = job.Id,
            Kind = JobEventKind.Confirmed,
            At = now,
            Detail = (updatedDraft is null ? "确认进件 " : "确认进件（已核对补全） ") + JobText.Label(job)
        });
        item.Disposition = IntakeDisposition.Confirmed;
        item.JobId = job.Id;
        return job;
    }

    public static void Reject(List<IntakeItem> intake, Guid intakeId)
    {
        var item = intake.Single(candidate => candidate.Id == intakeId);
        if (item.Disposition == IntakeDisposition.Confirmed)
            throw new InvalidOperationException("已经确认的进件不能驳回成待办。");
        item.Disposition = IntakeDisposition.Rejected;
    }

    public static JobEvent ProbeReschedule(
        List<Job> jobs,
        List<JobEvent> events,
        Guid jobId,
        DateTime? proposedStart,
        DateTime? proposedEnd,
        DateTime now)
    {
        var job = jobs.Single(candidate => candidate.Id == jobId);
        if (proposedStart is null && proposedEnd is null)
            throw new InvalidOperationException("请至少填写一个拟改期日期。");
        var before = events.Count;
        var ids = events.Select(item => item.Id).ToHashSet();
        var collisions = ExceptionStripCalculator.OverlapsForWindow(
            job.Id,
            ExceptionStripCalculator.GroupKey(job),
            proposedStart,
            proposedEnd,
            jobs,
            events);
        var report = JobText.BuildRescheduleProbe(job, proposedStart, proposedEnd, collisions);
        var created = Append(events, job.Id, JobEventKind.ProbeRecorded, now, report);
        if (events.Count != before + 1 || events.Take(before).Any(item => !ids.Contains(item.Id)))
            throw new InvalidOperationException("事件只能追加。");
        return created;
    }

    public static JobEvent Apply(List<Job> jobs, List<JobEvent> events, List<IntakeItem> intake, Guid jobId, JobActionKind kind, string? path, string? waiverNote, DateTime now)
    {
        var job = jobs.Single(candidate => candidate.Id == jobId);
        var before = events.Count;
        var ids = events.Select(item => item.Id).ToHashSet();
        JobEvent created = kind switch
        {
            JobActionKind.ChaseCopy => Append(events, job.Id, JobEventKind.ChaseCopied, now, JobText.BuildChase(job, events, intake)),
            JobActionKind.DeliveryCheck => CheckDelivery(job, events, path, now),
            JobActionKind.WriteTicket => WriteTicket(job, events, path, now),
            JobActionKind.ProbeCollision => Append(events, job.Id, JobEventKind.ProbeRecorded, now, JobText.BuildCollision(job, ExceptionStripCalculator.Overlaps(job, jobs, events))),
            JobActionKind.AttachEvidence => Attach(job, events, path, now),
            JobActionKind.RecordWaiver => Waive(job, events, waiverNote, now),
            _ => throw new InvalidOperationException("没有可执行的动作。")
        };
        if (events.Count != before + 1 || !ids.IsSupersetOf(ids) || events.Take(before).Any(item => !ids.Contains(item.Id)))
            throw new InvalidOperationException("事件只能追加。");
        return created;
    }

    static JobEvent CheckDelivery(Job job, List<JobEvent> events, string? path, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(path) || (!Directory.Exists(path) && !File.Exists(path)))
            throw new InvalidOperationException("要先选一个存在的文件夹或压缩包。");
        var names = JobTicketParser.ListNames(path);
        var text = JobText.BuildChecklist(job, path, names, events);
        var output = SiblingPath(path, "交付核对.txt", "交付核对");
        File.WriteAllText(output, text.Replace("\r\n", "\n"));
        return Append(events, job.Id, JobEventKind.DeliveryChecked, now, text + "已写入: " + output);
    }

    static JobEvent WriteTicket(Job job, List<JobEvent> events, string? path, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(path) || (!Directory.Exists(path) && !File.Exists(path)))
            throw new InvalidOperationException("要先选落地的文件夹或压缩包。");
        var output = SiblingPath(path, "作业条.txt", "作业条");
        File.WriteAllText(output, JobText.BuildTicket(job, events).Replace("\r\n", "\n"));
        return Append(events, job.Id, JobEventKind.TicketWritten, now, "已写出作业条: " + output);
    }

    static JobEvent Attach(Job job, List<JobEvent> events, string? path, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new InvalidOperationException("交付证据必须是本机上的一个文件。");
        return Append(events, job.Id, JobEventKind.EvidenceAttached, now, "交付证据: " + path, evidencePath: path);
    }

    static JobEvent Waive(Job job, List<JobEvent> events, string? note, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(note))
            throw new InvalidOperationException("书面弃权要写明原因。");
        return Append(events, job.Id, JobEventKind.WaiverRecorded, now, "书面弃权: " + note.Trim(), waiverNote: note.Trim());
    }

    static JobEvent Append(List<JobEvent> events, Guid jobId, JobEventKind kind, DateTime now, string detail, string evidencePath = "", string waiverNote = "")
    {
        var created = new JobEvent
        {
            JobId = jobId,
            Kind = kind,
            At = now,
            Detail = detail,
            EvidencePath = evidencePath,
            WaiverNote = waiverNote
        };
        events.Add(created);
        return created;
    }

    static string SiblingPath(string target, string fileName, string stem)
    {
        string directory;
        if (Directory.Exists(target)) directory = target;
        else directory = Path.GetDirectoryName(target) ?? ".";
        var candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate)) return candidate;
        return Path.Combine(directory, stem + "-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
    }
}
