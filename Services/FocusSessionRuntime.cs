using System.Windows.Threading;
using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

internal static class FocusDuration
{
    internal static string FormatClock(int totalSeconds)
    {
        var clamped = Math.Max(0, totalSeconds);
        var hours = clamped / 3600;
        var minutes = (clamped % 3600) / 60;
        var seconds = clamped % 60;
        return hours > 0 ? $"{hours}:{minutes:00}:{seconds:00}" : $"{minutes:00}:{seconds:00}";
    }

    internal static string FormatCompact(int totalSeconds)
    {
        if (totalSeconds <= 0) return string.Empty;
        if (totalSeconds < 60) return "<1m";
        var totalMinutes = totalSeconds / 60;
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours == 0) return $"{minutes}m";
        return minutes == 0 ? $"{hours}h" : $"{hours}h {minutes}m";
    }
}

/// <summary>
/// Tracks one lightweight local focus session (countdown or open stopwatch) at a time
/// and folds elapsed seconds into <see cref="TodoTask.TrackedSeconds"/> without writing
/// to disk on every timer tick.
/// </summary>
public sealed partial class AppRuntime
{
    private const int MaxFocusSegmentSeconds = 12 * 3600;
    private const int MinLoggedFocusSeconds = 60;

    internal static readonly (int? Minutes, string Label)[] FocusPresets =
    [
        (15, "15 分钟专注"),
        (25, "25 分钟专注"),
        (45, "45 分钟专注"),
        (null, "正计时（不设倒计时）")
    ];

    private DispatcherTimer? _focusTimer;
    private Guid? _focusTaskId;
    private bool _focusRunning;
    private DateTime _focusStartedUtc;
    private int _focusSessionSeconds;
    private int _focusFlushedSeconds;
    private bool _focusIsCountdown;
    private int _focusTargetSeconds;

    internal Func<DateTime> UtcNow { get; set; } = static () => DateTime.UtcNow;

    public event EventHandler? FocusChanged;

    public Guid? FocusedTaskId => _focusTaskId;
    public bool IsFocusActive => _focusTaskId.HasValue;
    public bool IsFocusRunning => _focusTaskId.HasValue && _focusRunning;
    public bool IsFocusPaused => _focusTaskId.HasValue && !_focusRunning;
    public bool FocusIsCountdown => _focusIsCountdown;
    public int FocusTargetSeconds => _focusTargetSeconds;
    public int FocusElapsedSeconds => _focusTaskId.HasValue ? _focusSessionSeconds + CurrentFocusSegmentSeconds() : 0;
    public int FocusRemainingSeconds => _focusIsCountdown ? Math.Max(0, _focusTargetSeconds - FocusElapsedSeconds) : 0;
    public int FocusDisplaySeconds => _focusIsCountdown ? FocusRemainingSeconds : FocusElapsedSeconds;

    public TodoTask? FocusedTask => _focusTaskId is { } id
        ? State.Tasks.FirstOrDefault(task => task.Id == id && !task.IsDeleted)
        : null;

    public int GetLiveTrackedSeconds(TodoTask task)
    {
        if (_focusTaskId != task.Id) return task.TrackedSeconds;
        var pending = Math.Max(0, FocusElapsedSeconds - _focusFlushedSeconds);
        return (int)Math.Min(int.MaxValue, (long)task.TrackedSeconds + pending);
    }

    public void StartFocus(TodoTask? task, int? countdownMinutes = 25)
    {
        if (task is null || task.IsDeleted || task.IsCompleted || !State.Tasks.Contains(task))
        {
            return;
        }

        if (_focusTaskId == task.Id && IsFocusPaused && MatchesFocusMode(countdownMinutes))
        {
            ToggleFocusPause();
            return;
        }

        if (_focusTaskId.HasValue)
        {
            FinishActiveFocusState(discardUnflushed: false, activityLabel: "专注记录", capAtTarget: false);
        }

        _focusTaskId = task.Id;
        _focusSessionSeconds = 0;
        _focusFlushedSeconds = 0;
        ApplyFocusTarget(countdownMinutes);
        _focusStartedUtc = UtcNow();
        _focusRunning = true;
        EnsureFocusTimer().Start();
        SaveAndRefresh();
        FocusChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleFocusPause()
    {
        if (!_focusTaskId.HasValue) return;
        if (_focusRunning)
        {
            FlushFocusDelta(capAtTarget: _focusIsCountdown);
            _focusRunning = false;
            _focusTimer?.Stop();
            PersistState();
        }
        else
        {
            if (FocusedTask is not { IsCompleted: false })
            {
                ClearFocusSession();
                return;
            }
            _focusStartedUtc = UtcNow();
            _focusRunning = true;
            EnsureFocusTimer().Start();
        }

        RefreshTrayAppearance();
        StateChanged?.Invoke(this, EventArgs.Empty);
        FocusChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetFocusDuration(int? countdownMinutes)
    {
        if (!_focusTaskId.HasValue) return;
        FlushFocusDelta(capAtTarget: false);
        ApplyFocusTarget(countdownMinutes);
        if (_focusIsCountdown && _focusSessionSeconds >= _focusTargetSeconds)
        {
            CompleteCountdownSession();
            return;
        }

        RefreshTrayAppearance();
        FocusChanged?.Invoke(this, EventArgs.Empty);
    }

    public void StopFocus(bool announce = true)
    {
        if (!_focusTaskId.HasValue) return;
        var summary = FinishActiveFocusState(discardUnflushed: false, activityLabel: "专注记录", capAtTarget: false);
        if (announce && summary is { } info && info.ElapsedSeconds > 0)
        {
            Notice = $"已保存专注记录：{info.Title}（{FocusDuration.FormatCompact(info.ElapsedSeconds)}）";
            NoticeTaskId = info.TaskId;
        }
        SaveAndRefresh();
        FocusChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CompleteFocusedTask()
    {
        var task = FocusedTask;
        if (task is null)
        {
            ClearFocusSession();
            return;
        }

        FinishActiveFocusState(discardUnflushed: false, activityLabel: "专注记录", capAtTarget: false);
        FocusChanged?.Invoke(this, EventArgs.Empty);
        ToggleTaskCompleted(task, true);
    }

    public void ResetTaskTrackedTime(TodoTask? task)
    {
        if (task is null || task.IsDeleted || !State.Tasks.Contains(task)) return;
        var clearedActive = _focusTaskId == task.Id;
        if (clearedActive)
        {
            FinishActiveFocusState(discardUnflushed: true, activityLabel: null, capAtTarget: false);
        }
        if (task.TrackedSeconds > 0)
        {
            task.TrackedSeconds = 0;
            task.UpdatedAt = DateTime.Now;
            RecordActivity(task, "清空耗时");
        }
        SaveAndRefresh();
        if (clearedActive) FocusChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void AdvanceFocusTick()
    {
        if (!_focusTaskId.HasValue || !_focusRunning) return;
        if (FocusedTask is not { IsCompleted: false })
        {
            ClearFocusSession();
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (_focusIsCountdown && FocusElapsedSeconds >= _focusTargetSeconds)
        {
            CompleteCountdownSession();
            return;
        }

        UpdateTrayTooltipText();
        FocusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CompleteCountdownSession()
    {
        var summary = FinishActiveFocusState(discardUnflushed: false, activityLabel: "完成专注", capAtTarget: true);
        SaveAndRefresh();
        FocusChanged?.Invoke(this, EventArgs.Empty);
        if (summary is not { } info) return;
        var duration = FocusDuration.FormatCompact(info.ElapsedSeconds);
        Notify("专注计时完成", $"{info.Title}（{duration}）");
        Announce($"专注完成：{info.Title}（{duration}）", info.TaskId);
    }

    private void EndFocusForTask(Guid taskId, bool discardUnflushed)
    {
        if (_focusTaskId != taskId) return;
        FinishActiveFocusState(discardUnflushed, discardUnflushed ? null : "专注记录", capAtTarget: false);
        FocusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ClearFocusSession()
    {
        _focusTimer?.Stop();
        _focusTaskId = null;
        _focusRunning = false;
        _focusSessionSeconds = 0;
        _focusFlushedSeconds = 0;
        _focusIsCountdown = false;
        _focusTargetSeconds = 0;
        FocusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void DisposeFocusTimer()
    {
        FlushFocusDelta(capAtTarget: _focusIsCountdown);
        _focusRunning = false;
        _focusTimer?.Stop();
        _focusTimer = null;
    }

    private (Guid TaskId, string Title, int ElapsedSeconds)? FinishActiveFocusState(bool discardUnflushed, string? activityLabel, bool capAtTarget)
    {
        var taskId = _focusTaskId;
        var task = taskId is { } id ? State.Tasks.FirstOrDefault(item => item.Id == id) : null;
        if (!discardUnflushed)
        {
            FlushFocusDelta(capAtTarget);
        }

        var elapsed = _focusSessionSeconds;
        var modeText = _focusIsCountdown ? $"{_focusTargetSeconds / 60} 分钟倒计时" : "正计时";
        _focusTimer?.Stop();
        _focusTaskId = null;
        _focusRunning = false;
        _focusSessionSeconds = 0;
        _focusFlushedSeconds = 0;
        _focusIsCountdown = false;
        _focusTargetSeconds = 0;

        if (task is not null && !discardUnflushed && activityLabel is not null && elapsed >= MinLoggedFocusSeconds)
        {
            RecordActivity(task, activityLabel, $"{FocusDuration.FormatCompact(elapsed)} · {modeText}");
        }

        return task is null ? null : (task.Id, task.Title, elapsed);
    }

    private void FlushFocusDelta(bool capAtTarget)
    {
        if (!_focusTaskId.HasValue) return;
        if (_focusRunning)
        {
            _focusSessionSeconds = (int)Math.Min(int.MaxValue, (long)_focusSessionSeconds + CurrentFocusSegmentSeconds());
            _focusStartedUtc = UtcNow();
        }

        if (capAtTarget && _focusIsCountdown && _focusSessionSeconds > _focusTargetSeconds)
        {
            _focusSessionSeconds = _focusTargetSeconds;
        }

        var delta = _focusSessionSeconds - _focusFlushedSeconds;
        if (delta <= 0) return;
        var task = State.Tasks.FirstOrDefault(item => item.Id == _focusTaskId.Value);
        if (task is not null)
        {
            task.TrackedSeconds = (int)Math.Min(int.MaxValue, (long)task.TrackedSeconds + delta);
            task.UpdatedAt = DateTime.Now;
        }
        _focusFlushedSeconds = _focusSessionSeconds;
    }

    private int CurrentFocusSegmentSeconds()
    {
        if (!_focusRunning) return 0;
        var seconds = (UtcNow() - _focusStartedUtc).TotalSeconds;
        if (!double.IsFinite(seconds) || seconds <= 0) return 0;
        return (int)Math.Min(MaxFocusSegmentSeconds, Math.Floor(seconds));
    }

    private void ApplyFocusTarget(int? countdownMinutes)
    {
        if (countdownMinutes is { } minutes && minutes > 0)
        {
            _focusIsCountdown = true;
            _focusTargetSeconds = Math.Clamp(minutes, 1, 240) * 60;
        }
        else
        {
            _focusIsCountdown = false;
            _focusTargetSeconds = 0;
        }
    }

    private bool MatchesFocusMode(int? countdownMinutes) => countdownMinutes is { } minutes && minutes > 0
        ? _focusIsCountdown && _focusTargetSeconds == Math.Clamp(minutes, 1, 240) * 60
        : !_focusIsCountdown;

    private DispatcherTimer EnsureFocusTimer()
    {
        if (_focusTimer is not null) return _focusTimer;
        _focusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _focusTimer.Tick += (_, _) => AdvanceFocusTick();
        return _focusTimer;
    }
}
