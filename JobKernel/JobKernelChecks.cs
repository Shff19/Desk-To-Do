using System.IO.Compression;
using System.Text.Json.Nodes;

namespace DeskTodoWidget.JobKernel;

public static class JobKernelChecks
{
    public static void Run(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);
        CheckMigration();
        CheckParser(directory);
        CheckWorkflow(directory);
        CheckIntakeCorrection();
        CheckStrip();
        CheckActions(directory);
        CheckV223LifecycleUpgrades(directory);
        CheckDemoFixture();
    }

    static void CheckIntakeCorrection()
    {
        var inbox = new List<IntakeItem>();
        var now = new DateTime(2026, 12, 9);
        var failed = JobWorkflow.IngestText(inbox, "一段原文", "邮件.csv", now).Single();
        Check(!JobWorkflow.TryCorrectIntake(inbox, failed.Id, "仍无字段", out _) && inbox.Count == 1
            && failed.Disposition == IntakeDisposition.Unrecognized && failed.Excerpt == "一段原文", "Failed correction must preserve the original.");
        Check(JobWorkflow.TryCorrectIntake(inbox, failed.Id, "客户: 甲\n---\n客户: 乙", out _)
            && inbox.Count == 2 && inbox[0] == failed && failed.Draft?.Client == "甲" && inbox[1].Draft?.Client == "乙"
            && inbox.All(i => i.Disposition == IntakeDisposition.PendingConfirmation && i.Origin == "邮件.csv" && i.ReceivedAt == now),
            "Corrected text must retain identity/provenance, support multiple tickets and await confirmation.");
        Check(!JobWorkflow.TryCorrectIntake(inbox, failed.Id, "客户: 重复", out _) && inbox.Count == 2, "Retry must not duplicate intake.");
        var jobs = new List<Job>();
        var events = new List<JobEvent>();
        JobWorkflow.Confirm(jobs, events, inbox, failed.Id, now);
        Check(jobs.Count == 1 && events.Single().Kind == JobEventKind.Confirmed && !JobPhase.IsLanded(events, jobs[0].Id),
            "Only confirmation creates a job; correction does not land it.");
    }

    static void CheckDemoFixture()
    {
        var demo = FindDemo();
        var today = DateTime.Today;
        Check(today >= new DateTime(2020, 2, 1) && today < new DateTime(2099, 12, 31),
            "The V3 demo fixture uses windows from 2020 through 2099.");
        var options = new System.Text.Json.JsonSerializerOptions
        {
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        };
        var probe = System.Text.Json.JsonSerializer.Deserialize<DemoFile>(File.ReadAllText(demo), options)
            ?? throw new InvalidOperationException("Demo fixture did not deserialize.");
        Check(probe.SchemaVersion == 5 && probe.Jobs.Count == 4 && probe.Events.Count == 4, "Demo fixture must already be schema 5 with four confirmed jobs.");
        Check(probe.Personal.Tasks.Count == 1 && probe.Personal.Tasks[0].Title == "个人备忘：不要升成作业单" && probe.Personal.Tasks[0].Repeat == "Weekly",
            "The demo personal todo must stay a repeating side-slot task.");
        Check(probe.Jobs.All(job => job.Client != probe.Personal.Tasks[0].Title), "The personal todo must not be copied into a job.");
        Check(probe.Intake.Count(item => item.Disposition == IntakeDisposition.PendingConfirmation) == 1, "Demo must show one pending intake.");
        Check(probe.Intake.Any(item => item.Disposition == IntakeDisposition.Unrecognized && item.FailureReason.Contains("未写入个人待办", StringComparison.Ordinal)),
            "Demo must show one unrecognized intake that did not become a todo.");
        var strip = ExceptionStripCalculator.Build(probe.Jobs, probe.Events, probe.Intake, today);
        Check(strip.Summary == "今日 2 单在窗，无冲突。另有 2 条需要处理。另有 1 条进件过了交付日仍待确认。",
            "Demo morning line drifted: " + strip.Summary);
        Check(strip.Rows.Any(row => row.Action == JobActionKind.ChaseCopy) && strip.Rows.Any(row => row.Action == JobActionKind.DeliveryCheck),
            "Demo exception rows must offer a chase draft and a delivery checklist.");
    }

    static string FindDemo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var hop = 0; hop < 8 && dir is not null; hop++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "TestData", "v3-demo", "desk-todo-native.json");
            if (File.Exists(candidate)) return candidate;
        }
        throw new InvalidOperationException("V3 demo fixture TestData/v3-demo/desk-todo-native.json was not found.");
    }

    sealed class DemoFile
    {
        public int SchemaVersion { get; set; }
        public List<Job> Jobs { get; set; } = [];
        public List<JobEvent> Events { get; set; } = [];
        public List<IntakeItem> Intake { get; set; } = [];
        public DemoPersonal Personal { get; set; } = new();
    }

    sealed class DemoPersonal
    {
        public List<DemoTask> Tasks { get; set; } = [];
    }

    sealed class DemoTask
    {
        public string Title { get; set; } = "";
        public string Repeat { get; set; } = "";
    }

    static void CheckMigration()
    {
        const string original = """
        {
          "schemaVersion": 4,
          "tasks": [{
            "title": "个人待办",
            "notes": "不要升成作业单",
            "repeat": "Weekly",
            "repeatAnchorDay": 31,
            "reminderAt": "2026-11-20T09:00:00"
          }],
          "notes": [{ "title": "侧槽便签", "content": "还在" }],
          "shortcuts": [{ "name": "本地文件夹", "target": "C:\\\\work" }],
          "quickDraft": { "title": "未保存的快记", "project": "手册" },
          "inlineDrafts": { "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa": { "text": ["草稿"] } },
          "reminderInbox": ["bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"],
          "dueReminderDeliveries": { "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb": "2026-11-12T09:00:00" },
          "taskActivities": [{ "action": "创建", "details": "历史也保留" }],
          "settings": { "widgetTheme": "ocean", "reminders": { "enabled": true } },
          "customProbe": "留下"
        }
        """;
        var migrated = JsonNode.Parse(JobSchema.MigrateJson(original))!.AsObject();
        Check(migrated["schemaVersion"]!.GetValue<int>() == 5, "Schema must become 5.");
        Check(migrated["tasks"] is null && migrated["notes"] is null && migrated["quickDraft"] is null, "Personal fields must leave the root.");
        var personal = migrated["personal"]!.AsObject();
        var task = personal["tasks"]![0]!.AsObject();
        Check(task["title"]!.GetValue<string>() == "个人待办", "Task title must stay on the personal slot.");
        Check(task["notes"]!.GetValue<string>() == "不要升成作业单", "Task notes must be preserved.");
        Check(task["repeat"]!.GetValue<string>() == "Weekly", "Repeat rule must be preserved.");
        Check(task["repeatAnchorDay"]!.GetValue<int>() == 31, "Repeat anchor day must be preserved.");
        Check(task["reminderAt"]!.GetValue<string>().StartsWith("2026-11-20", StringComparison.Ordinal), "Reminder must be preserved.");
        Check(personal["notes"]![0]!["title"]!.GetValue<string>() == "侧槽便签", "Notes must move into the personal slot.");
        Check(personal["shortcuts"]![0]!["name"]!.GetValue<string>() == "本地文件夹", "Shortcuts must move into the personal slot.");
        Check(personal["quickDraft"]!["title"]!.GetValue<string>() == "未保存的快记", "Quick draft must move into the personal slot.");
        Check(personal["inlineDrafts"]!["aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"]!["text"]![0]!.GetValue<string>() == "草稿", "Inline draft must move.");
        Check(personal["reminderInbox"]![0]!.GetValue<string>() == "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb", "Reminder inbox must move.");
        Check(personal["dueReminderDeliveries"]!.AsObject().ContainsKey("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"), "Delivered reminders must move.");
        Check(personal["taskActivities"]![0]!["details"]!.GetValue<string>() == "历史也保留", "Activity history must move.");
        Check(migrated["settings"]!["widgetTheme"]!.GetValue<string>() == "ocean", "Settings stay at the root.");
        Check(migrated["customProbe"]!.GetValue<string>() == "留下", "Unknown root fields must stay.");
        Check(migrated["jobs"]!.AsArray().Count == 0 && migrated["events"]!.AsArray().Count == 0 && migrated["intake"]!.AsArray().Count == 0,
            "Migration must not invent jobs, events or intake.");
        var again = JsonNode.Parse(JobSchema.MigrateJson(migrated.ToJsonString()))!.AsObject();
        Check(again["personal"]!["tasks"]![0]!["title"]!.GetValue<string>() == "个人待办" && again["jobs"]!.AsArray().Count == 0,
            "Migrating schema 5 again must keep the personal slot and an empty job list.");

        foreach (var future in new[] { "{\"schemaVersion\":99,\"tasks\":[]}", "{\"schemaVersion\":6,\"personal\":{\"tasks\":[]}}" })
        {
            try
            {
                JobSchema.MigrateJson(future);
                throw new InvalidOperationException("Future schema was accepted.");
            }
            catch (InvalidDataException ex)
            {
                Check(ex.Message == JobSchema.FutureMessage, "Future schema must keep the existing refusal message.");
            }
        }
        foreach (var broken in new[] { "{", "null", "[]" })
        {
            try
            {
                JobSchema.MigrateJson(broken);
                throw new InvalidOperationException("Broken JSON was accepted.");
            }
            catch (System.Text.Json.JsonException)
            {
            }
        }
    }

    static void CheckParser(string directory)
    {
        var good = Path.Combine(directory, "good.txt");
        File.WriteAllText(good, """
        desk-todo-job: 1
        客户: 北辰出版
        语对: en-US > zh-CN
        量: 3200字
        文件数: 4
        窗口: 2026-11-10 ~ 2026-11-14
        项目: 秋季手册
        缺文件: ch03.docx; glossary.xlsx
        已到: ch01.docx; ch02.docx
        """);
        var parsed = JobTicketParser.ParsePath(good);
        Check(parsed.Drafts.Count == 1 && parsed.FailureReason is null, "A job ticket must parse.");
        var draft = parsed.Drafts[0];
        Check(draft.Client == "北辰出版" && draft.LanguagePair == "en-US > zh-CN" && draft.VolumeText == "3200字" && draft.FileCount == 4,
            "Ticket fields must be kept.");
        Check(draft.WindowStart == new DateTime(2026, 11, 10) && draft.WindowEnd == new DateTime(2026, 11, 14) && draft.Project == "秋季手册",
            "Window and project must parse.");
        Check(draft.MissingFiles.SequenceEqual(["ch03.docx", "glossary.xlsx"]) && draft.ReceivedFiles.Count == 2, "File lists must parse.");

        var titleCsv = Path.Combine(directory, "titles.csv");
        File.WriteAllText(titleCsv, "标题,日期,备注\n买牛奶,2026-11-12,不要写成作业\n");
        var rejected = JobTicketParser.ParsePath(titleCsv);
        Check(rejected.Drafts.Count == 0 && rejected.FailureReason is not null && rejected.FailureReason.Contains("未写入个人待办", StringComparison.Ordinal),
            "A title CSV must fail closed and must not become a job draft.");
        Check(rejected.Drafts.All(item => item.Client != "买牛奶" && item.Source != "买牛奶" && item.Project != "买牛奶"),
            "A failed title row must not be stored as a job name.");

        var garbage = Path.Combine(directory, "garbage.txt");
        File.WriteAllText(garbage, "hello this is not a job\n");
        Check(JobTicketParser.ParsePath(garbage).Drafts.Count == 0, "Unstructured text must be unrecognized.");
        var binary = Path.Combine(directory, "binary.bin");
        File.WriteAllBytes(binary, [0x61, 0x00, 0x62]);
        Check(JobTicketParser.ParsePath(binary).FailureReason!.Contains("二进制", StringComparison.Ordinal), "NUL files must not become jobs.");

        var onlyProject = Path.Combine(directory, "project-only.txt");
        File.WriteAllText(onlyProject, "项目: 只有项目名\n");
        Check(JobTicketParser.ParsePath(onlyProject).Drafts.Count == 0, "A project name alone is not a job ticket.");

        var csv = Path.Combine(directory, "jobs.csv");
        File.WriteAllText(csv, "客户,语对,截止\n北辰,en-US > zh-CN,2026-11-14\n南门,ja-JP > zh-CN,2026-12-01\n");
        var rows = JobTicketParser.ParsePath(csv);
        Check(rows.Drafts.Count == 2 && rows.Drafts[0].Client == "北辰" && rows.Drafts[1].WindowEnd == new DateTime(2026, 12, 1),
            "A job CSV must yield one pending draft per row.");

        var emptyFolder = Path.Combine(directory, "empty-folder");
        Directory.CreateDirectory(emptyFolder);
        Check(JobTicketParser.ParsePath(emptyFolder).Drafts.Count == 0, "An empty folder must be unrecognized.");

        var loose = Path.Combine(directory, "loose-folder");
        Directory.CreateDirectory(loose);
        File.WriteAllText(Path.Combine(loose, "ch01.txt"), "a");
        File.WriteAllText(Path.Combine(loose, "notes.txt"), "b");
        var looseParsed = JobTicketParser.ParsePath(loose);
        Check(looseParsed.Drafts.Count == 1 && looseParsed.Drafts[0].FileCount == 2 && looseParsed.Drafts[0].Source == "loose-folder",
            "A folder of files must become one partial job, not a title per file.");

        var ticketFolder = Path.Combine(directory, "ticket-folder");
        Directory.CreateDirectory(ticketFolder);
        File.WriteAllText(Path.Combine(ticketFolder, "作业条.txt"), "客户: 票据客户\n文件数: 1\n");
        File.WriteAllText(Path.Combine(ticketFolder, "extra.txt"), "ignore");
        var ticketParsed = JobTicketParser.ParsePath(ticketFolder);
        Check(ticketParsed.Drafts.Count == 1 && ticketParsed.Drafts[0].Client == "票据客户" && ticketParsed.Drafts[0].FileCount == 1,
            "A folder with a job ticket must parse the ticket rather than every file name.");

        var zipFolder = Path.Combine(directory, "zip-src");
        Directory.CreateDirectory(zipFolder);
        File.WriteAllText(Path.Combine(zipFolder, "a.docx"), "a");
        File.WriteAllText(Path.Combine(zipFolder, "b.docx"), "b");
        var zipPath = Path.Combine(directory, "bundle.zip");
        ZipFile.CreateFromDirectory(zipFolder, zipPath);
        var zipParsed = JobTicketParser.ParsePath(zipPath);
        Check(zipParsed.Drafts.Count == 1 && zipParsed.Drafts[0].FileCount == 2 && zipParsed.Drafts[0].Source == "bundle.zip",
            "A zip must become one partial job from its entries.");
    }

    static void CheckWorkflow(string directory)
    {
        var intake = new List<IntakeItem>();
        var jobs = new List<Job>();
        var events = new List<JobEvent>();
        var bad = Path.Combine(directory, "titles.csv");
        var good = Path.Combine(directory, "good.txt");
        var failed = JobWorkflow.Ingest(intake, bad, new DateTime(2026, 11, 12, 9, 0, 0));
        Check(failed.Count == 1 && failed[0].Disposition == IntakeDisposition.Unrecognized && jobs.Count == 0,
            "A failed parse must land in the unrecognized slot and must not create a job.");
        var pending = JobWorkflow.Ingest(intake, good, new DateTime(2026, 11, 12, 9, 5, 0));
        Check(pending.Count == 1 && pending[0].Disposition == IntakeDisposition.PendingConfirmation && pending[0].Draft!.Client == "北辰出版",
            "A successful parse must wait for confirmation.");
        try
        {
            JobWorkflow.Confirm(jobs, events, intake, failed[0].Id, DateTime.Now);
            throw new InvalidOperationException("Unrecognized intake was confirmed.");
        }
        catch (InvalidOperationException)
        {
        }
        Check(jobs.Count == 0, "Rejecting confirmation of an unrecognized file must not create a job.");
        var job = JobWorkflow.Confirm(jobs, events, intake, pending[0].Id, new DateTime(2026, 11, 12, 10, 0, 0));
        Check(jobs.Count == 1 && events.Count == 1 && events[0].Kind == JobEventKind.Confirmed && events[0].JobId == job.Id,
            "Confirmation appends one confirmed event and one job.");
        Check(pending[0].Disposition == IntakeDisposition.Confirmed && pending[0].JobId == job.Id, "The intake row must point at the job.");
        try
        {
            JobWorkflow.Confirm(jobs, events, intake, pending[0].Id, DateTime.Now);
            throw new InvalidOperationException("Intake was confirmed twice.");
        }
        catch (InvalidOperationException)
        {
        }
        Check(jobs.Count == 1 && events.Count == 1, "A second confirmation must not append another job.");
        JobWorkflow.Reject(intake, failed[0].Id);
        Check(failed[0].Disposition == IntakeDisposition.Rejected && jobs.Count == 1, "Rejection must not create a job or a personal todo.");
        var kept = events[0].Id;
        var chase = JobWorkflow.Apply(jobs, events, intake, job.Id, JobActionKind.ChaseCopy, null, null, new DateTime(2026, 11, 12, 11, 0, 0));
        Check(events.Count == 2 && events[0].Id == kept && chase.Kind == JobEventKind.ChaseCopied, "Actions append and must not rewrite earlier events.");
        Check(chase.Detail.Contains("截止: 2026-11-14", StringComparison.Ordinal)
            && chase.Detail.Contains("最后进件: 2026-11-12 10:00", StringComparison.Ordinal)
            && chase.Detail.Contains("ch03.docx", StringComparison.Ordinal)
            && chase.Detail.Contains("glossary.xlsx", StringComparison.Ordinal),
            "The chase draft must include the deadline, last intake and missing names.");
        Check(!JobPhase.IsLanded(events, job.Id), "A chase must not mark the job landed.");
    }

    static void CheckStrip()
    {
        var today = new DateTime(2026, 11, 12);
        var cleanA = JobOf("北辰出版", "秋季手册", today.AddDays(-10), new DateTime(2099, 12, 31));
        var cleanB = JobOf("南门", "术语表", today.AddDays(-10), new DateTime(2099, 12, 31));
        var chase = JobOf("西岭", "手册修订", new DateTime(2019, 1, 1), new DateTime(2020, 1, 1));
        chase.MissingFiles = ["ch03.docx", "glossary.xlsx"];
        var delivery = JobOf("东街", "已收包", new DateTime(2019, 1, 1), new DateTime(2020, 1, 1));
        var jobs = new List<Job> { cleanA, cleanB, chase, delivery };
        var events = jobs.Select(job => new JobEvent { JobId = job.Id, Kind = JobEventKind.Confirmed, At = today.AddDays(-1) }).ToList();
        var pending = new IntakeItem
        {
            Disposition = IntakeDisposition.PendingConfirmation,
            Draft = new JobDraft { Client = "海港社", WindowEnd = new DateTime(2020, 1, 15) }
        };
        var later = new IntakeItem
        {
            Disposition = IntakeDisposition.PendingConfirmation,
            Draft = new JobDraft { Client = "还早", WindowEnd = today.AddDays(30) }
        };
        var strip = ExceptionStripCalculator.Build(jobs, events, [pending, later], today);
        Check(strip.CleanInWindow == 2 && strip.Rows.Count == 2 && strip.UnconfirmedDue == 1, "Clean jobs stay collapsed; only conflicts and overdue intake are counted.");
        Check(strip.Summary == "今日 2 单在窗，无冲突。另有 2 条需要处理。另有 1 条进件过了交付日仍待确认。",
            "The morning line must keep the no-conflict sentence and name the exceptions. Was: " + strip.Summary);
        Check(strip.Rows.Single(row => row.JobId == chase.Id).Action == JobActionKind.ChaseCopy, "Missing files choose the chase draft.");
        Check(strip.Rows.Single(row => row.JobId == delivery.Id).Action == JobActionKind.DeliveryCheck, "A missed window without missing files chooses the checklist.");
        Check(strip.Rows.All(row => row.JobId != cleanA.Id && row.JobId != cleanB.Id), "In-window jobs without conflicts must not expand.");

        var overlapA = JobOf("同一客户", "重叠项目", today, today.AddDays(5));
        var overlapB = JobOf("同一客户", "重叠项目", today.AddDays(1), today.AddDays(8));
        var overlapEvents = new List<JobEvent>
        {
            new() { JobId = overlapA.Id, Kind = JobEventKind.Confirmed, At = today },
            new() { JobId = overlapB.Id, Kind = JobEventKind.Confirmed, At = today }
        };
        var overlapped = ExceptionStripCalculator.Build([overlapA, overlapB], overlapEvents, [], today);
        Check(overlapped.CleanInWindow == 0 && overlapped.Rows.Count == 2
            && overlapped.Rows.All(row => row.Action == JobActionKind.ProbeCollision),
            "Same-project overlapping windows must surface as collisions.");
        Check(overlapped.Summary == "2 条已偏离窗口或会误点。", "Overlaps are the mis-click case, not a calm line.");

        var archived = JobOf("存档", "project", today, today.AddDays(10));
        var first = JobOf("甲", "Project", today, today.AddDays(3));
        var second = JobOf("乙", " PROJECT ", today.AddDays(3), today.AddDays(6));
        var third = JobOf("丙", "project", today, today.AddDays(6));
        var grouped = new[] { archived, first, second, third, cleanA };
        var history = new List<JobEvent> { new() { JobId = archived.Id, Kind = JobEventKind.WaiverRecorded, At = today } };
        var conflicts = ExceptionStripCalculator.Build(grouped, history, [], today);
        Check(conflicts.Rows.Select(r => r.JobId).SequenceEqual([first.Id, second.Id, third.Id])
            && conflicts.Rows[0].Reason.Contains(JobText.Label(second), StringComparison.Ordinal)
            && conflicts.CleanInWindow == 1, "Collision grouping must trim keys, ignore case and archive, include shared endpoints and respect input order.");
        history.Add(new JobEvent { JobId = second.Id, Kind = JobEventKind.EvidenceAttached, At = today });
        history.Add(new JobEvent { JobId = third.Id, Kind = JobEventKind.WaiverRecorded, At = today });
        var clean = ExceptionStripCalculator.ActiveCleanJobs(grouped, history, today);
        Check(clean.SequenceEqual([first, cleanA]) && JobLedger.Build(grouped, history, today).Count(r => r.Stage == JobStage.InWindow) == 2,
            "New landing events must remove collisions immediately and keep the drawer and ledger consistent.");

        events.Add(new JobEvent { JobId = delivery.Id, Kind = JobEventKind.EvidenceAttached, At = today, EvidencePath = "proof.zip" });
        var afterEvidence = ExceptionStripCalculator.Build(jobs, events, [], today);
        Check(afterEvidence.Rows.All(row => row.JobId != delivery.Id), "Landed jobs leave the exception strip.");
        Check(JobPhase.IsLanded(events, delivery.Id), "Evidence is what marks a job landed.");
    }

    static void CheckActions(string directory)
    {
        var today = new DateTime(2026, 11, 12, 12, 0, 0);
        var missing = JobOf("西岭", "手册修订", new DateTime(2019, 1, 1), new DateTime(2020, 1, 1));
        missing.MissingFiles = ["ch03.docx"];
        var missingJobs = new List<Job> { missing };
        var missingEvents = new List<JobEvent> { new() { JobId = missing.Id, Kind = JobEventKind.Confirmed, At = today.AddHours(-2) } };
        var folder = Path.Combine(directory, "delivery");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "ch01.docx"), "present");
        var check = JobWorkflow.Apply(missingJobs, missingEvents, [], missing.Id, JobActionKind.DeliveryCheck, folder, null, today);
        Check(check.Kind == JobEventKind.DeliveryChecked && check.Detail.Contains("仍缺: ch03.docx", StringComparison.Ordinal)
            && check.Detail.Contains("已见到: （无）", StringComparison.Ordinal) && File.Exists(Path.Combine(folder, "交付核对.txt")),
            "The checklist must record missing names and write a local file.");
        Check(!JobPhase.IsLanded(missingEvents, missing.Id), "A checklist is not delivery evidence.");
        Check(ExceptionStripCalculator.Choose(missing, missingEvents, today, missingJobs) == JobActionKind.ChaseCopy,
            "Missing files keep the chase draft as the next action.");

        var job = JobOf("东街", "已收包", new DateTime(2019, 1, 1), new DateTime(2020, 1, 1));
        job.ReceivedFiles = ["ch01.docx"];
        var jobs = new List<Job> { job };
        var events = new List<JobEvent> { new() { JobId = job.Id, Kind = JobEventKind.Confirmed, At = today.AddHours(-1), Detail = "确认进件" } };
        var intake = new List<IntakeItem>();
        var before = events.Select(item => item.Id).ToArray();

        try
        {
            JobWorkflow.Apply(jobs, events, intake, job.Id, JobActionKind.AttachEvidence, " ", null, today);
            throw new InvalidOperationException("Empty evidence was accepted.");
        }
        catch (InvalidOperationException)
        {
        }
        Check(events.Count == 1 && events[0].Id == before[0] && !JobPhase.IsLanded(events, job.Id), "Refused evidence must not append or land the job.");

        try
        {
            JobWorkflow.Apply(jobs, events, intake, job.Id, JobActionKind.RecordWaiver, null, "  ", today);
            throw new InvalidOperationException("Blank waiver was accepted.");
        }
        catch (InvalidOperationException)
        {
        }
        Check(!JobPhase.IsLanded(events, job.Id), "A blank waiver must not land the job.");

        var ready = Path.Combine(directory, "ready");
        Directory.CreateDirectory(ready);
        var ticket = JobWorkflow.Apply(jobs, events, intake, job.Id, JobActionKind.WriteTicket, ready, null, today);
        Check(ticket.Kind == JobEventKind.TicketWritten, "Writing a ticket appends its own event.");
        var ticketPath = Directory.GetFiles(ready, "作业条*.txt").Single();
        var roundTrip = JobTicketParser.ParsePath(ticketPath);
        Check(roundTrip.Drafts.Count == 1 && roundTrip.Drafts[0].Client == "东街" && roundTrip.Drafts[0].ReceivedFiles.Contains("ch01.docx"),
            "The written ticket must parse back into the same job fields.");
        Check(!JobPhase.IsLanded(events, job.Id), "A downstream ticket must not mark the job landed.");
        var checkedEvent = JobWorkflow.Apply(jobs, events, intake, job.Id, JobActionKind.DeliveryCheck, ready, null, today);
        Check(checkedEvent.Kind == JobEventKind.DeliveryChecked && !JobPhase.IsLanded(events, job.Id), "Checking a folder still does not land the job.");
        Check(ExceptionStripCalculator.Choose(job, events, today, jobs) == JobActionKind.AttachEvidence,
            "After the checklist and ticket, the only forward step is evidence.");

        var proof = Path.Combine(ready, "proof.zip");
        File.WriteAllText(proof, "evidence");
        var evidence = JobWorkflow.Apply(jobs, events, intake, job.Id, JobActionKind.AttachEvidence, proof, null, today);
        Check(evidence.Kind == JobEventKind.EvidenceAttached && evidence.EvidencePath == proof && JobPhase.IsLanded(events, job.Id),
            "A real local file is the evidence that lands the job.");
        var chaseAfter = JobWorkflow.Apply(jobs, events, intake, job.Id, JobActionKind.ChaseCopy, null, null, today.AddMinutes(5));
        Check(JobPhase.IsLanded(events, job.Id) && events[0].Id == before[0] && chaseAfter.Kind == JobEventKind.ChaseCopied,
            "Later events cannot walk a landed job backwards, and earlier events stay put.");

        var other = JobOf("东街", "已收包", new DateTime(2019, 6, 1), new DateTime(2019, 8, 1));
        jobs.Add(other);
        var collision = JobWorkflow.Apply(jobs, events, intake, job.Id, JobActionKind.ProbeCollision, null, null, today.AddMinutes(6));
        Check(collision.Detail.Contains("东街", StringComparison.Ordinal) && collision.Kind == JobEventKind.ProbeRecorded,
            "The collision note must name the other window.");

        var waived = JobOf("弃权客户", "单独项目", new DateTime(2019, 1, 1), new DateTime(2019, 2, 1));
        var waivedJobs = new List<Job> { waived };
        var waivedEvents = new List<JobEvent>();
        var waiver = JobWorkflow.Apply(waivedJobs, waivedEvents, [], waived.Id, JobActionKind.RecordWaiver, null, "客户书面取消这一单", today);
        Check(waiver.Kind == JobEventKind.WaiverRecorded && waiver.WaiverNote.Contains("书面取消", StringComparison.Ordinal) && JobPhase.IsLanded(waivedEvents, waived.Id),
            "A written waiver is the other way a job can land.");
    }

    static void CheckV223LifecycleUpgrades(string directory)
    {
        var today = new DateTime(2026, 11, 18, 10, 0, 0);

        // 1. Event-sourced missing file reconciliation: arriving files clear ChaseCopy trap without mutating Job or old events.
        var arrivedFolder = Path.Combine(directory, "arrived-delivery");
        Directory.CreateDirectory(arrivedFolder);
        File.WriteAllText(Path.Combine(arrivedFolder, "ch03.docx"), "arrived");
        var missingJob = JobOf("北辰", "补齐测试", new DateTime(2026, 11, 10), new DateTime(2026, 11, 17));
        missingJob.MissingFiles = ["ch03.docx", "glossary.xlsx"];
        var mJobs = new List<Job> { missingJob };
        var mEvents = new List<JobEvent> { new() { JobId = missingJob.Id, Kind = JobEventKind.Confirmed, At = today.AddDays(-2) } };
        Check(ExceptionStripCalculator.Choose(missingJob, mEvents, today, mJobs) == JobActionKind.ChaseCopy, "Initially missing both files.");
        JobWorkflow.Apply(mJobs, mEvents, [], missingJob.Id, JobActionKind.DeliveryCheck, arrivedFolder, null, today);
        Check(missingJob.MissingFiles.Count == 2, "Original Job.MissingFiles snapshot must remain immutable.");
        Check(JobPhase.EffectiveMissingFiles(missingJob, mEvents).SequenceEqual(["glossary.xlsx"]), "Partial arrival leaves only remaining missing file.");
        var partialChase = JobText.BuildChase(missingJob, mEvents, []);
        Check(!partialChase.Contains("ch03.docx", StringComparison.Ordinal) && partialChase.Contains("glossary.xlsx", StringComparison.Ordinal),
            "Chase draft must only list still-missing files.");
        File.WriteAllText(Path.Combine(arrivedFolder, "glossary.xlsx"), "arrived-too");
        JobWorkflow.Apply(mJobs, mEvents, [], missingJob.Id, JobActionKind.DeliveryCheck, arrivedFolder, null, today.AddMinutes(5));
        Check(JobPhase.EffectiveMissingFiles(missingJob, mEvents).Count == 0, "All missing files verified via DeliveryChecked.");
        Check(ExceptionStripCalculator.Choose(missingJob, mEvents, today, mJobs) == JobActionKind.WriteTicket,
            "Once missing files are verified and DeliveryChecked exists, overdue job advances to WriteTicket instead of looping on ChaseCopy.");

        // 2. TSV, split locale columns, Chinese dates, multi-ticket paste, and strict fail-closed on non-job text.
        var intake = new List<IntakeItem>();
        var tsvText = "客户\t源语言\t目标语言\t字数\t交付日\n星海游戏\ten-US\tja-JP\t12000 words\t2026年11月25日\n";
        var tsvCreated = JobWorkflow.IngestText(intake, tsvText, "剪贴板", today);
        Check(tsvCreated.Count == 1 && tsvCreated[0].Disposition == IntakeDisposition.PendingConfirmation
            && tsvCreated[0].Draft!.LanguagePair == "en-US > ja-JP"
            && tsvCreated[0].Draft!.WindowEnd == new DateTime(2026, 11, 25),
            "Clipboard TSV with split source/target language and Chinese date must parse into PendingConfirmation.");

        var multiText = "客户: 甲方A\n语对: zh-CN > en-US\n---\n客户: 甲方B\n语对: zh-CN > de-DE\n";
        var multiCreated = JobWorkflow.IngestText(intake, multiText, "剪贴板", today);
        Check(multiCreated.Count == 2 && multiCreated[1].Draft!.Client == "甲方B", "Multi-block paste must yield two drafts.");

        var badPaste = JobWorkflow.IngestText(intake, "下午去买咖啡", "剪贴板", today);
        Check(badPaste.Count == 1 && badPaste[0].Disposition == IntakeDisposition.Unrecognized
            && badPaste[0].FailureReason.Contains("未写入个人待办", StringComparison.Ordinal),
            "Unstructured clipboard paste must land in Unrecognized without becoming a todo.");

        // 3. Pre-confirmation draft completion for partial folder/ZIP intake.
        var partialFolder = Path.Combine(directory, "raw-drop");
        Directory.CreateDirectory(partialFolder);
        File.WriteAllText(Path.Combine(partialFolder, "ui.json"), "{}");
        var folderIntake = JobWorkflow.Ingest(intake, partialFolder, today).Single();
        var completedDraft = folderIntake.Draft!.Clone();
        completedDraft.Client = "补充客户";
        completedDraft.LanguagePair = "en-US > ko-KR";
        completedDraft.WindowStart = new DateTime(2026, 11, 18);
        completedDraft.WindowEnd = new DateTime(2026, 11, 28);
        var cJobs = new List<Job>();
        var cEvents = new List<JobEvent>();
        var confirmedJob = JobWorkflow.Confirm(cJobs, cEvents, intake, folderIntake.Id, today, completedDraft);
        Check(confirmedJob.Client == "补充客户" && confirmedJob.LanguagePair == "en-US > ko-KR"
            && cEvents.Single().Detail.Contains("已核对补全", StringComparison.Ordinal),
            "Edited draft confirmation must create a complete job and append a Confirmed event.");

        // 4. What-if reschedule collision simulator & Ledger CSV formula guard.
        var sibling = JobOf("补充客户", "", new DateTime(2026, 11, 26), new DateTime(2026, 12, 02));
        cJobs.Add(sibling);
        cEvents.Add(new JobEvent { JobId = sibling.Id, Kind = JobEventKind.Confirmed, At = today });
        var preview = JobLedger.PreviewReschedule(confirmedJob, new DateTime(2026, 11, 20), new DateTime(2026, 11, 27), cJobs, cEvents);
        Check(preview.Collisions.Count == 1 && preview.Collisions[0].Id == sibling.Id && cEvents.Count == 2,
            "Read-only reschedule preview must detect collisions without appending events.");
        var probeEvt = JobWorkflow.ProbeReschedule(cJobs, cEvents, confirmedJob.Id, new DateTime(2026, 11, 20), new DateTime(2026, 11, 27), today.AddMinutes(10));
        Check(probeEvt.Kind == JobEventKind.ProbeRecorded && cEvents.Count == 3 && confirmedJob.WindowEnd == new DateTime(2026, 11, 28),
            "Recording a reschedule probe appends ProbeRecorded without mutating job dates.");

        var formulaJob = JobOf("=HYPERLINK(\"http://evil\")", "安全项目", today.Date, today.Date.AddDays(5));
        var ledgerCsv = JobLedger.ExportCsv([confirmedJob, formulaJob], cEvents, today.Date);
        Check(ledgerCsv.Contains("\"'=HYPERLINK", StringComparison.Ordinal), "JobLedger CSV export must neutralize spreadsheet formula triggers.");
        var ledgerMd = JobLedger.ExportMarkdown(cJobs, cEvents, intake, today.Date);
        Check(ledgerMd.Contains("作业台账简报", StringComparison.Ordinal) && ledgerMd.Contains("补充客户", StringComparison.Ordinal),
            "JobLedger Markdown briefing must summarize jobs and intake.");

        // 5. F4/F8/F9/F10 regressions: reject malformed collection types, preserve >40 file count & start-only window, align ActiveCleanJobs with InWindow.
        var threw = false;
        try { JobSchema.MigrateJson("{\"schemaVersion\":5,\"events\":{}}"); }
        catch (System.Text.Json.JsonException) { threw = true; }
        Check(threw, "MigrateJson must reject non-array events instead of silently clearing them.");

        var bigFolder = Path.Combine(directory, "many-files");
        Directory.CreateDirectory(bigFolder);
        for (var fi = 1; fi <= 45; fi++) File.WriteAllText(Path.Combine(bigFolder, $"f{fi:D2}.txt"), "x");
        var bigParse = JobTicketParser.ParsePath(bigFolder);
        Check(string.IsNullOrEmpty(bigParse.FailureReason) && bigParse.Drafts.Single().FileCount == 45 && bigParse.Drafts.Single().ReceivedFiles.Count == 40,
            "Folder intake must record full file count (45) while capping preview names at 40.");

        var startOnlyJob = new Job
        {
            Client = "起日测试", LanguagePair = "en > zh", WindowStart = new DateTime(2030, 1, 6), CreatedAt = today
        };
        var startTicket = JobText.BuildTicket(startOnlyJob);
        var reparsedStart = JobTicketParser.ParseText(startTicket, "ticket");
        Check(string.IsNullOrEmpty(reparsedStart.FailureReason) && reparsedStart.Drafts.Single().WindowStart == new DateTime(2030, 1, 6),
            "BuildTicket/ParsePath must roundtrip single-sided WindowStart.");

        var futureJob = JobOf("未来单", "", today.Date.AddDays(5), today.Date.AddDays(8));
        var cleanStrip = ExceptionStripCalculator.Build([futureJob], [], [], today.Date);
        var activeClean = ExceptionStripCalculator.ActiveCleanJobs([futureJob], [], today.Date);
        Check(cleanStrip.CleanInWindow == 0 && activeClean.Count == 0,
            "ActiveCleanJobs must match CleanInWindow and exclude future jobs not yet in window.");
    }

    static Job JobOf(string client, string project, DateTime start, DateTime end) => new()
    {
        Client = client,
        Project = project,
        LanguagePair = "en-US > zh-CN",
        WindowStart = start,
        WindowEnd = end,
        CreatedAt = start
    };

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Job kernel: " + message);
    }
}
