using System.Globalization;
using System.Text;

namespace DeskTodoWidget.JobKernel;

public static class JobText
{
    public static string Label(Job job)
    {
        var who = First(job.Client, job.Source, job.Project, "未命名作业");
        var parts = new List<string> { who };
        if (!string.IsNullOrWhiteSpace(job.LanguagePair)) parts.Add(job.LanguagePair);
        if (job.FileCount is > 0) parts.Add($"{job.FileCount} 个文件");
        else if (!string.IsNullOrWhiteSpace(job.VolumeText)) parts.Add(job.VolumeText);
        if (job.WindowEnd is { } end) parts.Add("截止 " + end.ToString("M月d日", CultureInfo.GetCultureInfo("zh-CN")));
        return string.Join(" · ", parts);
    }

    public static string ActionLabel(JobActionKind kind) => kind switch
    {
        JobActionKind.ChaseCopy => "复制催稿草稿",
        JobActionKind.DeliveryCheck => "对照文件夹生成核对单",
        JobActionKind.WriteTicket => "写出作业条文件",
        JobActionKind.ProbeCollision => "列出会撞上的窗口",
        JobActionKind.AttachEvidence => "记下交付证据",
        JobActionKind.RecordWaiver => "书面弃权",
        _ => ""
    };

    public static string EventKindLabel(JobEventKind kind) => kind switch
    {
        JobEventKind.Confirmed => "确认进件",
        JobEventKind.ChaseCopied => "复制催稿",
        JobEventKind.DeliveryChecked => "交付核对",
        JobEventKind.TicketWritten => "写出作业条",
        JobEventKind.ProbeRecorded => "窗口试算",
        JobEventKind.EvidenceAttached => "交付证据落地",
        JobEventKind.WaiverRecorded => "书面弃权落地",
        _ => kind.ToString()
    };

    public static string FormatDay(DateTime? value)
        => value is { } day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "（未写）";

    public static string BuildChase(Job job, IEnumerable<JobEvent> events, IEnumerable<IntakeItem> intake)
    {
        var eventList = events as IReadOnlyList<JobEvent> ?? events.ToList();
        DateTime? last = null;
        foreach (var item in eventList)
        {
            if (item is not null && item.JobId == job.Id && (last is null || item.At > last)) last = item.At;
        }
        foreach (var item in intake)
        {
            if (item is not null && item.JobId == job.Id && (last is null || item.ReceivedAt > last)) last = item.ReceivedAt;
        }

        var missing = JobPhase.EffectiveMissingFiles(job, eventList);
        var builder = new StringBuilder();
        builder.Append("催稿\n");
        builder.Append("客户: ").Append(Blank(job.Client)).Append('\n');
        builder.Append("来源: ").Append(Blank(job.Source)).Append('\n');
        builder.Append("项目: ").Append(Blank(job.Project)).Append('\n');
        builder.Append("语对: ").Append(Blank(job.LanguagePair)).Append('\n');
        builder.Append("截止: ").Append(FormatDay(job.WindowEnd)).Append('\n');
        builder.Append("最后进件: ");
        builder.Append(last is { } at ? at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "（没有记录）");
        builder.Append('\n');
        builder.Append("仍缺: ").Append(missing.Count == 0 ? "（无）" : string.Join("、", missing)).Append('\n');
        return builder.ToString();
    }

    public static string BuildTicket(Job job, IEnumerable<JobEvent>? events = null)
    {
        var eventList = events?.ToList() ?? [];
        var missing = eventList.Count > 0 ? JobPhase.EffectiveMissingFiles(job, eventList) : job.MissingFiles;
        var received = eventList.Count > 0 ? JobPhase.EffectiveReceivedFiles(job, eventList) : job.ReceivedFiles;
        var builder = new StringBuilder();
        builder.Append("desk-todo-job: 1\n");
        builder.Append("客户: ").Append(job.Client).Append('\n');
        builder.Append("来源: ").Append(job.Source).Append('\n');
        builder.Append("语对: ").Append(job.LanguagePair).Append('\n');
        builder.Append("量: ").Append(job.VolumeText).Append('\n');
        if (job.FileCount is { } count) builder.Append("文件数: ").Append(count.ToString(CultureInfo.InvariantCulture)).Append('\n');
        if (job.WindowStart is { } start && job.WindowEnd is { } end)
            builder.Append("窗口: ").Append(FormatDay(start)).Append(" ~ ").Append(FormatDay(end)).Append('\n');
        else if (job.WindowEnd is { } due)
            builder.Append("截止: ").Append(FormatDay(due)).Append('\n');
        else if (job.WindowStart is { } startOnly)
            builder.Append("开始: ").Append(FormatDay(startOnly)).Append('\n');
        builder.Append("项目: ").Append(job.Project).Append('\n');
        builder.Append("缺文件: ").Append(string.Join("; ", missing)).Append('\n');
        builder.Append("已到: ").Append(string.Join("; ", received)).Append('\n');
        return builder.ToString();
    }

    public static string BuildChecklist(Job job, string target, IReadOnlyList<string> names, IEnumerable<JobEvent>? events = null)
    {
        var eventList = events?.ToList();
        var pendingMissing = eventList is { Count: > 0 } ? JobPhase.EffectiveMissingFiles(job, eventList) : job.MissingFiles;
        var missing = pendingMissing.Where(file => !names.Contains(file, StringComparer.OrdinalIgnoreCase)).ToList();
        var found = pendingMissing.Where(file => names.Contains(file, StringComparer.OrdinalIgnoreCase)).ToList();
        var builder = new StringBuilder();
        builder.Append("交付核对\n");
        builder.Append("作业: ").Append(Label(job)).Append('\n');
        builder.Append("对照: ").Append(target).Append('\n');
        builder.Append("截止: ").Append(FormatDay(job.WindowEnd)).Append('\n');
        builder.Append("已见到: ").Append(found.Count == 0 ? "（无）" : string.Join("、", found)).Append('\n');
        builder.Append("仍缺: ").Append(missing.Count == 0 ? "（无）" : string.Join("、", missing)).Append('\n');
        builder.Append("目录内文件数: ").Append(names.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
        return builder.ToString();
    }

    public static string BuildCollision(Job job, IReadOnlyList<Job> others)
    {
        var builder = new StringBuilder();
        builder.Append("接下这条变更会撞上的窗口\n");
        builder.Append("这条: ").Append(Label(job)).Append('\n');
        if (others.Count == 0)
        {
            builder.Append("不会撞上其他未落地的窗口。\n");
            return builder.ToString();
        }
        foreach (var other in others)
        {
            builder.Append("- ").Append(Label(other));
            builder.Append(" · ").Append(FormatDay(other.WindowStart)).Append(" ~ ").Append(FormatDay(other.WindowEnd)).Append('\n');
        }
        return builder.ToString();
    }

    public static string BuildRescheduleProbe(Job job, DateTime? proposedStart, DateTime? proposedEnd, IReadOnlyList<Job> collisions)
    {
        var start = proposedStart?.Date;
        var end = proposedEnd?.Date;
        if (start is { } s && end is { } e && s > e) (start, end) = (e, s);
        var builder = new StringBuilder();
        builder.Append("改期窗口试算\n");
        builder.Append("作业: ").Append(Label(job)).Append('\n');
        builder.Append("原窗口: ").Append(FormatDay(job.WindowStart)).Append(" ~ ").Append(FormatDay(job.WindowEnd)).Append('\n');
        builder.Append("拟改期: ").Append(FormatDay(start)).Append(" ~ ").Append(FormatDay(end)).Append('\n');
        if (collisions.Count == 0)
        {
            builder.Append("结论: 不会撞上同组其他未落地的窗口。\n");
            return builder.ToString();
        }
        builder.Append("结论: 会撞上 ").Append(collisions.Count.ToString(CultureInfo.InvariantCulture)).Append(" 单未落地窗口：\n");
        foreach (var other in collisions)
        {
            builder.Append("- ").Append(Label(other));
            builder.Append(" · ").Append(FormatDay(other.WindowStart)).Append(" ~ ").Append(FormatDay(other.WindowEnd)).Append('\n');
        }
        return builder.ToString();
    }

    static string First(params string[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";

    static string Blank(string value) => string.IsNullOrWhiteSpace(value) ? "（未写）" : value.Trim();
}
