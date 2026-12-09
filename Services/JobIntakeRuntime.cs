using System.Text;
using System.Windows;
using DeskTodoWidget.JobKernel;
using DeskTodoWidget.Views;
using Microsoft.Win32;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    public void IngestJobPaths(IReadOnlyList<string> paths)
    {
        var before = State.Tasks.Count;
        var pending = 0;
        var failed = 0;
        foreach (var path in paths.Where(path => !string.IsNullOrWhiteSpace(path)))
        {
            foreach (var item in JobWorkflow.Ingest(State.Intake, path, DateTime.Now))
            {
                if (item.Disposition == IntakeDisposition.Unrecognized) failed++;
                else pending++;
            }
        }

        if (State.Tasks.Count != before) throw new InvalidOperationException("进件不得写入个人待办。");
        SaveAndRefresh();
        Announce(failed == 0
            ? $"已放入待确认 {pending} 条。"
            : $"待确认 {pending} 条，待识别 {failed} 条。未写入个人待办。");
    }

    public void IngestJobText(string? text, string origin = "剪贴板")
    {
        var before = State.Tasks.Count;
        var pending = 0;
        var failed = 0;
        foreach (var item in JobWorkflow.IngestText(State.Intake, text, origin, DateTime.Now))
        {
            if (item.Disposition == IntakeDisposition.Unrecognized) failed++;
            else pending++;
        }

        if (State.Tasks.Count != before) throw new InvalidOperationException("进件不得写入个人待办。");
        SaveAndRefresh();
        Announce(failed == 0
            ? $"已从{origin}放入待确认 {pending} 条。"
            : $"待确认 {pending} 条，待识别 {failed} 条。未写入个人待办。");
    }

    public void ConfirmIntake(Guid intakeId, JobDraft? updatedDraft = null)
    {
        var before = State.Tasks.Count;
        JobWorkflow.Confirm(State.Jobs, State.Events, State.Intake, intakeId, DateTime.Now, updatedDraft);
        if (State.Tasks.Count != before) throw new InvalidOperationException("确认进件不得写入个人待办。");
        SaveAndRefresh();
        Announce("已确认作业单。没有交付证据或书面弃权，不会标为落地。");
    }

    internal void CorrectIntake(Window owner, IntakeItem item)
    {
        IntakeConfirmWindow.PromptPasteText(owner, item, text =>
        {
            if (!JobWorkflow.TryCorrectIntake(State.Intake, item.Id, text, out var error)) return error;
            SaveAndRefresh();
            Announce("修正后的进件已转为待确认。");
            return null;
        });
    }

    public void RejectIntake(Guid intakeId)
    {
        var before = State.Tasks.Count;
        JobWorkflow.Reject(State.Intake, intakeId);
        if (State.Tasks.Count != before) throw new InvalidOperationException("驳回进件不得写入个人待办。");
        SaveAndRefresh();
        Announce("已驳回。没有写入个人待办。");
    }

    public string ApplyJobAction(Guid jobId, JobActionKind kind, string? path, string? waiverNote)
    {
        var before = State.Tasks.Count;
        var created = JobWorkflow.Apply(State.Jobs, State.Events, State.Intake, jobId, kind, path, waiverNote, DateTime.Now);
        if (State.Tasks.Count != before) throw new InvalidOperationException("作业动作不得写入个人待办。");
        SaveAndRefresh();
        return created.Detail;
    }

    public string ProbeJobReschedule(Guid jobId, DateTime? proposedStart, DateTime? proposedEnd)
    {
        var before = State.Tasks.Count;
        var created = JobWorkflow.ProbeReschedule(State.Jobs, State.Events, jobId, proposedStart, proposedEnd, DateTime.Now);
        if (State.Tasks.Count != before) throw new InvalidOperationException("作业动作不得写入个人待办。");
        SaveAndRefresh();
        return created.Detail;
    }

    public void ExportJobLedger(Window owner)
    {
        var picker = new SaveFileDialog
        {
            Title = "导出作业台账（CSV / Markdown 简报）",
            FileName = $"作业台账-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            Filter = "作业台账表格 (*.csv)|*.csv|作业台账简报 (*.md)|*.md",
            AddExtension = true
        };
        if (picker.ShowDialog(owner) != true) return;
        try
        {
            if (picker.FileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            {
                var markdown = JobLedger.ExportMarkdown(State.Jobs, State.Events, State.Intake, DateTime.Today);
                File.WriteAllText(picker.FileName, markdown.Replace("\r\n", "\n"), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            else
            {
                var csv = JobLedger.ExportCsv(State.Jobs, State.Events, DateTime.Today);
                File.WriteAllText(picker.FileName, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            }
            Announce("已导出作业台账：" + Path.GetFileName(picker.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ThemedMessageBox.Show(owner, ex.Message, "导出作业台账失败");
        }
    }

    public void ShowJobDetails(Guid jobId)
    {
        var job = State.Jobs.FirstOrDefault(candidate => candidate.Id == jobId);
        if (job is null) return;
        if (!_jobDetailWindows.TryGetValue(job.Id, out var window))
        {
            window = new JobDetailsWindow(this, job) { Icon = ManagementWindow?.Icon ?? WidgetWindow?.Icon };
            _jobDetailWindows.Add(job.Id, window);
            window.Closed += (_, _) => { _jobDetailWindows.Remove(job.Id); RefreshWindowLayers(); };
            window.StateChanged += (_, _) => RefreshWindowLayers();
        }
        window.Show();
        window.WindowState = WindowState.Normal;
        RefreshWindowLayers();
        window.Activate();
    }
}
