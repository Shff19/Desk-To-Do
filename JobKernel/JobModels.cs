namespace DeskTodoWidget.JobKernel;

public enum JobEventKind
{
    Confirmed,
    ChaseCopied,
    DeliveryChecked,
    TicketWritten,
    ProbeRecorded,
    EvidenceAttached,
    WaiverRecorded
}

public enum IntakeDisposition
{
    PendingConfirmation,
    Unrecognized,
    Confirmed,
    Rejected
}

public enum JobActionKind
{
    None,
    ChaseCopy,
    DeliveryCheck,
    WriteTicket,
    ProbeCollision,
    AttachEvidence,
    RecordWaiver
}

public sealed class Job
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Client { get; set; } = "";
    public string Source { get; set; } = "";
    public string LanguagePair { get; set; } = "";
    public string VolumeText { get; set; } = "";
    public int? FileCount { get; set; }
    public DateTime? WindowStart { get; set; }
    public DateTime? WindowEnd { get; set; }
    public string Project { get; set; } = "";
    public List<string> MissingFiles { get; set; } = [];
    public List<string> ReceivedFiles { get; set; } = [];
    public string Origin { get; set; } = "";
    public DateTime CreatedAt { get; set; }

    public void Normalize()
    {
        Client = (Client ?? "").Trim();
        Source = (Source ?? "").Trim();
        LanguagePair = (LanguagePair ?? "").Trim();
        VolumeText = (VolumeText ?? "").Trim();
        Project = (Project ?? "").Trim();
        Origin = (Origin ?? "").Trim();
        if (FileCount is < 0) FileCount = 0;
        MissingFiles = Clean(MissingFiles);
        ReceivedFiles = Clean(ReceivedFiles);
        if (WindowStart is { } start) WindowStart = start.Date;
        if (WindowEnd is { } end) WindowEnd = end.Date;
        if (WindowStart is { } left && WindowEnd is { } right && left > right)
        {
            WindowStart = right;
            WindowEnd = left;
        }
    }

    static List<string> Clean(List<string>? values)
        => (values ?? []).Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public sealed class JobDraft
{
    public string Client { get; set; } = "";
    public string Source { get; set; } = "";
    public string LanguagePair { get; set; } = "";
    public string VolumeText { get; set; } = "";
    public int? FileCount { get; set; }
    public DateTime? WindowStart { get; set; }
    public DateTime? WindowEnd { get; set; }
    public string Project { get; set; } = "";
    public List<string> MissingFiles { get; set; } = [];
    public List<string> ReceivedFiles { get; set; } = [];

    public bool HasSignal
        => !string.IsNullOrWhiteSpace(Client)
           || !string.IsNullOrWhiteSpace(Source)
           || !string.IsNullOrWhiteSpace(LanguagePair)
           || !string.IsNullOrWhiteSpace(VolumeText)
           || FileCount is > 0
           || WindowStart is not null
           || WindowEnd is not null
           || MissingFiles.Count > 0
           || ReceivedFiles.Count > 0;

    public JobDraft Clone() => new()
    {
        Client = Client ?? "",
        Source = Source ?? "",
        LanguagePair = LanguagePair ?? "",
        VolumeText = VolumeText ?? "",
        FileCount = FileCount,
        WindowStart = WindowStart,
        WindowEnd = WindowEnd,
        Project = Project ?? "",
        MissingFiles = (MissingFiles ?? []).ToList(),
        ReceivedFiles = (ReceivedFiles ?? []).ToList()
    };

    public Job ToJob(string origin, DateTime now)
    {
        var job = new Job
        {
            Client = Client,
            Source = Source,
            LanguagePair = LanguagePair,
            VolumeText = VolumeText,
            FileCount = FileCount,
            WindowStart = WindowStart,
            WindowEnd = WindowEnd,
            Project = Project,
            MissingFiles = (MissingFiles ?? []).ToList(),
            ReceivedFiles = (ReceivedFiles ?? []).ToList(),
            Origin = origin,
            CreatedAt = now
        };
        job.Normalize();
        return job;
    }
}

public sealed class JobEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobId { get; set; }
    public JobEventKind Kind { get; set; }
    public DateTime At { get; set; }
    public string Detail { get; set; } = "";
    public string EvidencePath { get; set; } = "";
    public string WaiverNote { get; set; } = "";

    public void Normalize()
    {
        Detail ??= "";
        EvidencePath = (EvidencePath ?? "").Trim();
        WaiverNote = (WaiverNote ?? "").Trim();
    }
}

public sealed class IntakeItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public IntakeDisposition Disposition { get; set; }
    public string Origin { get; set; } = "";
    public string Excerpt { get; set; } = "";
    public string FailureReason { get; set; } = "";
    public JobDraft? Draft { get; set; }
    public Guid? JobId { get; set; }
    public DateTime ReceivedAt { get; set; }

    public void Normalize()
    {
        Origin = (Origin ?? "").Trim();
        FailureReason = (FailureReason ?? "").Trim();
        Excerpt = Excerpt ?? "";
        if (Excerpt.Length > 240) Excerpt = Excerpt[..240];
        if (Draft is not null)
        {
            Draft.MissingFiles ??= [];
            Draft.ReceivedFiles ??= [];
        }
    }
}

public static class JobPhase
{
    static readonly char[] NameSeparators = ['、', ',', '，', ';', '；'];

    public static bool IsLanded(IEnumerable<JobEvent> events, Guid jobId)
        => events.Any(item => item is not null && item.JobId == jobId && item.Kind is JobEventKind.EvidenceAttached or JobEventKind.WaiverRecorded);

    public static JobEvent? LandingEvent(IEnumerable<JobEvent> events, Guid jobId)
        => events
            .Where(item => item is not null && item.JobId == jobId && item.Kind is JobEventKind.EvidenceAttached or JobEventKind.WaiverRecorded)
            .OrderByDescending(item => item.At)
            .FirstOrDefault();

    /// <summary>
    /// Projects remaining missing files from the initial job snapshot plus append-only DeliveryChecked events,
    /// without mutating either the original Job or historical JobEvents.
    /// </summary>
    public static IReadOnlyList<string> EffectiveMissingFiles(Job job, IEnumerable<JobEvent> events)
    {
        if (job.MissingFiles.Count == 0) return [];
        var verified = VerifiedSeenFiles(events, job.Id);
        if (verified.Count == 0) return job.MissingFiles;
        return job.MissingFiles.Where(file => !verified.Contains(file)).ToList();
    }

    public static IReadOnlyList<string> EffectiveReceivedFiles(Job job, IEnumerable<JobEvent> events)
    {
        var combined = new List<string>(job.ReceivedFiles);
        foreach (var seen in VerifiedSeenFiles(events, job.Id))
        {
            if (!combined.Contains(seen, StringComparer.OrdinalIgnoreCase))
                combined.Add(seen);
        }
        return combined;
    }

    static HashSet<string> VerifiedSeenFiles(IEnumerable<JobEvent> events, Guid jobId)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in events)
        {
            if (item is null || item.JobId != jobId || item.Kind != JobEventKind.DeliveryChecked || string.IsNullOrWhiteSpace(item.Detail))
                continue;
            foreach (var rawLine in item.Detail.Replace("\r\n", "\n").Split('\n'))
            {
                var line = rawLine.Trim();
                if (!line.StartsWith("已见到:", StringComparison.Ordinal) && !line.StartsWith("已见到：", StringComparison.Ordinal))
                    continue;
                var payload = line[4..].Trim();
                if (payload.Length == 0 || payload is "（无）" or "(无)" or "无")
                    continue;
                foreach (var token in payload.Split(NameSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (token is not ("（无）" or "(无)" or "无"))
                        seen.Add(token);
                }
            }
        }
        return seen;
    }
}
