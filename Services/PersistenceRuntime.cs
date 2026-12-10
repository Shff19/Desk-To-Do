using System.Threading.Tasks;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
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
        State.Normalize();
        byte[] snapshot;
        try
        {
            snapshot = _store.SerializeSnapshot(State);
        }
        catch (Exception)
        {
            PersistState();
            return;
        }
        lock (_backgroundSaveGate)
        {
            _backgroundSaveTask = _backgroundSaveTask.ContinueWith(_ =>
            {
                try
                {
                    _store.SaveSnapshot(snapshot);
                    if (LastSaveError is not null)
                    {
                        RunOnUi(() =>
                        {
                            LastSaveError = null;
                            _saveRetryTimer.Stop();
                            SaveStatusChanged?.Invoke(this, EventArgs.Empty);
                        });
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    RunOnUi(() =>
                    {
                        var previousError = LastSaveError;
                        LastSaveError = exception.Message;
                        if (!_isExiting)
                        {
                            _saveRetryTimer.Start();
                            if (previousError is null)
                            {
                                Notify("修改尚未保存", "写入本地数据失败。修改仍在内存中，程序将每 15 秒重试，请勿强制退出。");
                            }
                        }
                        if (previousError != LastSaveError) SaveStatusChanged?.Invoke(this, EventArgs.Empty);
                    });
                }
            }, TaskScheduler.Default);
        }
    }

    private void WaitForBackgroundSave()
    {
        Task pending;
        lock (_backgroundSaveGate) pending = _backgroundSaveTask;
        try { pending.GetAwaiter().GetResult(); }
        catch { }
    }

    public bool PersistState()
    {
        WaitForBackgroundSave();
        var previousError = LastSaveError;
        try
        {
            _store.Save(State);
            LastSaveError = null;
            _saveRetryTimer.Stop();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LastSaveError = exception.Message;
            if (!_isExiting)
            {
                _saveRetryTimer.Start();
                if (previousError is null)
                {
                    Notify("修改尚未保存", "写入本地数据失败。修改仍在内存中，程序将每 15 秒重试，请勿强制退出。");
                }
            }
        }

        if (previousError != LastSaveError)
        {
            SaveStatusChanged?.Invoke(this, EventArgs.Empty);
        }
        return !HasUnsavedChanges;
    }

    public bool TrySavePendingChanges()
    {
        FlushFocusDelta(capAtTarget: _focusIsCountdown);
        foreach (var noteWindow in _noteWindows.Values.ToList())
        {
            noteWindow.FlushPendingChanges();
        }
        return PersistState();
    }
}
