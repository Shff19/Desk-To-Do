using System.Threading.Tasks;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    private readonly object _backgroundSaveGate = new();
    private Task _backgroundSaveTask = Task.CompletedTask;
    private (byte[] Snapshot, long Revision)? _queuedSave;
    private long _saveRevision;

    public void PersistWidgetPosition(double left, double top, bool background = false)
    {
        State.Settings.WidgetLeft = left;
        State.Settings.WidgetTop = top;
        if (background) PersistStateBackground();
        else PersistState();
    }

    public void PersistStateBackground()
    {
        if (_isExiting)
        {
            PersistState();
            return;
        }
        // Capture the mutable workspace on the dispatcher. Only immutable bytes go to the writer.
        var snapshot = _store.SerializeSnapshot(State);
        lock (_backgroundSaveGate)
        {
            // At most one write in flight and one newer full snapshot waiting for it.
            if (_queuedSave is null)
                _backgroundSaveTask = _backgroundSaveTask.ContinueWith(_ => WriteQueuedSave(), TaskScheduler.Default);
            _queuedSave = (snapshot, ++_saveRevision);
        }
    }

    private void WriteQueuedSave()
    {
        (byte[] Snapshot, long Revision) save;
        lock (_backgroundSaveGate)
        {
            save = _queuedSave!.Value;
            _queuedSave = null;
        }
        string? error = null;
        try { _store.SaveSnapshot(save.Snapshot); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex.Message; }

        // An explicit save on the UI thread may be waiting for this task. Never wait back.
        var revision = save.Revision;
        _saveRetryTimer.Dispatcher.InvokeAsync(() =>
        {
            if (!_isExiting && revision == _saveRevision) UpdateSaveStatus(error);
        });
    }

    public bool PersistState()
    {
        ++_saveRevision;
        _backgroundSaveTask.GetAwaiter().GetResult();
        string? error = null;
        try { _store.Save(State); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex.Message; }
        UpdateSaveStatus(error);
        return error is null;
    }

    private void UpdateSaveStatus(string? error)
    {
        var previousError = LastSaveError;
        LastSaveError = error;
        if (error is null) _saveRetryTimer.Stop();
        else if (!_isExiting)
        {
            _saveRetryTimer.Start();
            if (previousError is null)
                Notify("修改尚未保存", "写入本地数据失败。修改仍在内存中，程序将每 15 秒重试，请勿强制退出。");
        }
        if (previousError != error) SaveStatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CapturePendingChanges()
    {
        FlushFocusDelta();
        WidgetWindow?.CapturePendingChanges();
        foreach (var noteWindow in _noteWindows.Values)
            noteWindow.CapturePendingChanges();
    }

    public bool TrySavePendingChanges()
    {
        CapturePendingChanges();
        return PersistState();
    }

    internal bool TryPrepareForExit()
    {
        CapturePendingChanges();
        // Normalization trims history to 2,000 entries. Stage the final entry on a copy
        // so a failed exit neither loses an older entry nor ends the running session.
        var history = State.TaskActivities;
        if (_focusSessionSeconds >= MinLoggedFocusSeconds && FocusedTask is { } task)
        {
            State.TaskActivities = [.. history];
            RecordFocusActivity(task, "专注记录");
        }
        if (!PersistState())
        {
            State.TaskActivities = history;
            return false;
        }
        _isExiting = true;
        ClearFocusSession(notify: false);
        return true;
    }
}
