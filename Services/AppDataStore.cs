using System.Text.Json;
using System.Text.Json.Serialization;
using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

/// <summary>
/// Keeps all personal data in one local JSON file. Writes are atomic so a power loss
/// cannot replace a usable data file with a partially-written one.
/// </summary>
public sealed class AppDataStore
{
    private readonly bool _importPortableData;
    private readonly JsonSerializerOptions _serializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public AppDataStore(string? dataFilePath = null)
    {
#if PORTABLE
        dataFilePath ??= Path.Combine(AppContext.BaseDirectory, "Data", "desk-todo-native.json");
#endif
        _importPortableData = dataFilePath is null;
        DataFilePath = Path.GetFullPath(dataFilePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DeskTodoWidget",
            "desk-todo-native.json"));
        PortableDataFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DeskTodoWidget",
            "desk-todo-portable.json");
    }

    public string DataFilePath { get; }
    public string PortableDataFilePath { get; }

    public string? LastLoadWarning { get; private set; }

    public AppState Load()
    {
        LastLoadWarning = null;
        AppState state;
        try
        {
            var raw = File.ReadAllText(DataFilePath);
            var migrated = JobSchema.MigrateJson(raw);
            state = JsonSerializer.Deserialize<AppState>(migrated, _serializerOptions)
                ?? throw new JsonException("数据文件不包含有效的工作区。");
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            var imported = _importPortableData ? TryImportPortableState() : null;
            if (imported is not null)
            {
                Save(imported);
                return imported;
            }
            return new AppState();
        }
        catch (JsonException)
        {
            // The whole JSON document is unreadable. Preserve the exact original bytes before falling back
            // to a blank workspace; returning empty data without a backup would let the next save destroy the
            // user's only copy. A failed backup therefore propagates instead of being swallowed.
            var backup = BackupUnreadableOrThrow();
            LastLoadWarning = $"数据格式损坏，已备份原文件并使用空白工作区。\n备份位置：{backup}";
            return new AppState();
        }

        // The document parsed, but individual records may still be corrupt. Drop only the broken
        // items so a single bad row cannot take the entire workspace down with it.
        var skipped = RepairInPlace(state);
        state.Normalize();
        if (skipped.Count > 0)
        {
            var backup = BackupUnreadableOrThrow();
            LastLoadWarning = $"已跳过 {string.Join("、", skipped)}，其余数据已正常载入。"
                + $"\n原始文件已备份：{backup}";
        }
        return state;
    }

    /// <summary>
    /// Removes records that cannot be normalized (null entries or malformed task checklists) in place,
    /// returning a short human-readable description of what was dropped.
    /// </summary>
    private static List<string> RepairInPlace(AppState state)
    {
        var skipped = new List<string>();

        if (state.Jobs is { } jobs)
        {
            var dropped = 0;
            for (var index = jobs.Count - 1; index >= 0; index--)
            {
                if (jobs[index] is null) { jobs.RemoveAt(index); dropped++; }
            }
            if (dropped > 0) skipped.Add($"{dropped} 张损坏的作业单");
        }

        if (state.Events is { } events)
        {
            var dropped = 0;
            for (var index = events.Count - 1; index >= 0; index--)
            {
                if (events[index] is null) { events.RemoveAt(index); dropped++; }
            }
            if (dropped > 0) skipped.Add($"{dropped} 条损坏的作业事件");
        }

        if (state.Intake is { } intake)
        {
            var dropped = 0;
            for (var index = intake.Count - 1; index >= 0; index--)
            {
                if (intake[index] is null) { intake.RemoveAt(index); dropped++; }
            }
            if (dropped > 0) skipped.Add($"{dropped} 条损坏的进件记录");
        }

        if (state.Tasks is { } tasks)
        {
            var dropped = 0;
            for (var index = tasks.Count - 1; index >= 0; index--)
            {
                if (tasks[index] is null) { tasks.RemoveAt(index); dropped++; continue; }
                try
                {
                    tasks[index].Normalize();
                }
                catch (JsonException)
                {
                    tasks.RemoveAt(index);
                    dropped++;
                }
            }
            if (dropped > 0) skipped.Add($"{dropped} 个损坏的事项");
        }

        if (state.Notes is { } notes)
        {
            var dropped = 0;
            for (var index = notes.Count - 1; index >= 0; index--)
            {
                if (notes[index] is null) { notes.RemoveAt(index); dropped++; }
            }
            if (dropped > 0) skipped.Add($"{dropped} 个损坏的便签");
        }

        if (state.Shortcuts is { } shortcuts)
        {
            var dropped = 0;
            for (var index = shortcuts.Count - 1; index >= 0; index--)
            {
                if (shortcuts[index] is null) { shortcuts.RemoveAt(index); dropped++; }
            }
            if (dropped > 0) skipped.Add($"{dropped} 个损坏的快捷方式");
        }

        return skipped;
    }

    /// <summary>Copies the current data file to an ".unreadable-*.json" sibling and returns the backup path.
    /// Any I/O failure propagates, because the caller is about to discard the loaded workspace.</summary>
    private string BackupUnreadableOrThrow()
    {
        var backup = $"{DataFilePath}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json";
        File.Copy(DataFilePath, backup, overwrite: false);
        return backup;
    }

    public byte[] SerializeSnapshot(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Normalize();
        return JsonSerializer.SerializeToUtf8Bytes(state, _serializerOptions);
    }

    public void Save(AppState state)
    {
        SaveSnapshot(SerializeSnapshot(state));
    }

    public void SaveSnapshot(byte[] utf8Json)
    {
        ArgumentNullException.ThrowIfNull(utf8Json);

        var directory = Path.GetDirectoryName(DataFilePath)
            ?? throw new InvalidOperationException("无法确定数据目录。");
        Directory.CreateDirectory(directory);

        var temporaryFile = Path.Combine(
            directory,
            $".{Path.GetFileName(DataFilePath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = File.Create(temporaryFile))
            {
                stream.Write(utf8Json);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(DataFilePath))
            {
                var backupDirectory = Path.Combine(directory, "backups");
                Directory.CreateDirectory(backupDirectory);
                var dailyBackup = Path.Combine(backupDirectory, $"{Path.GetFileNameWithoutExtension(DataFilePath)}-{DateTime.Today:yyyyMMdd}.json");
                var createdDailyBackup = !File.Exists(dailyBackup);
                if (createdDailyBackup) File.Copy(DataFilePath, dailyBackup, overwrite: false);
                File.Replace(temporaryFile, DataFilePath, DataFilePath + ".previous.json");
                // Prune only when a new daily snapshot was created. Never touch other user files.
                if (createdDailyBackup)
                {
                    var prefix = Path.GetFileNameWithoutExtension(DataFilePath) + "-";
                    foreach (var old in Directory.GetFiles(backupDirectory, prefix + "????????.json")
                                 .Where(p =>
                                 {
                                     var stem = Path.GetFileNameWithoutExtension(p);
                                     return stem.Length == prefix.Length + 8
                                         && DateTime.TryParseExact(
                                             stem.AsSpan(prefix.Length),
                                             "yyyyMMdd",
                                             System.Globalization.CultureInfo.InvariantCulture,
                                             System.Globalization.DateTimeStyles.None,
                                             out _);
                                 })
                                 .OrderByDescending(Path.GetFileName).Skip(14))
                    {
                        try { File.Delete(old); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                    }
                }
            }
            else File.Move(temporaryFile, DataFilePath);
        }
        finally
        {
            if (File.Exists(temporaryFile))
            {
                try
                {
                    File.Delete(temporaryFile);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Preserve the original write failure; leftover temporary files are never loaded.
                }
            }
        }
    }

    public static AppState ReadBackup(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > 20 * 1024 * 1024) throw new InvalidDataException("备份不存在或超过 20 MB。");
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() } };
        var raw = File.ReadAllText(path);
        using var document = JsonDocument.Parse(raw);
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("schemaVersion", out _)
            || !HasWorkspacePayload(document.RootElement)) throw new InvalidDataException("不是有效的桌面待办备份。");
        var migrated = JobSchema.MigrateJson(raw);
        var state = JsonSerializer.Deserialize<AppState>(migrated, options) ?? throw new InvalidDataException("备份为空。");
        if (state.Tasks?.Any(t => t is null) == true || state.Notes?.Any(n => n is null) == true || state.Shortcuts?.Any(s => s is null) == true
            || state.Jobs?.Any(job => job is null) == true || state.Events?.Any(item => item is null) == true || state.Intake?.Any(item => item is null) == true)
            throw new InvalidDataException("备份含有无效项目。");
        state.Normalize();
        var tasks = state.Tasks ?? [];
        var shortcuts = state.Shortcuts ?? [];
        var notes = state.Notes ?? [];
        var jobs = state.Jobs ?? [];
        var events = state.Events ?? [];
        var intake = state.Intake ?? [];
        if (tasks.Select(t => t.Id).Distinct().Count() != tasks.Count
            || shortcuts.Select(s => s.Id).Distinct().Count() != shortcuts.Count
            || notes.Select(n => n.Id).Distinct().Count() != notes.Count
            || jobs.Select(job => job.Id).Distinct().Count() != jobs.Count
            || events.Select(item => item.Id).Distinct().Count() != events.Count
            || intake.Select(item => item.Id).Distinct().Count() != intake.Count) throw new InvalidDataException("备份中有重复的项目 ID。");
        return state;
    }

    static bool HasWorkspacePayload(JsonElement root)
    {
        if (root.TryGetProperty("tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array) return true;
        if (root.TryGetProperty("jobs", out var jobs) && jobs.ValueKind == JsonValueKind.Array) return true;
        return root.TryGetProperty("personal", out var personal)
            && personal.ValueKind == JsonValueKind.Object
            && personal.TryGetProperty("tasks", out var personalTasks)
            && personalTasks.ValueKind == JsonValueKind.Array;
    }

    public static void Export(AppState state, string path)
    {
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() } };
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporary)) { JsonSerializer.Serialize(stream, state, options); stream.Flush(true); }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private AppState? TryImportPortableState()
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(PortableDataFilePath));
            var root = document.RootElement;
            var state = new AppState { SchemaVersion = 3 };

            if (root.TryGetProperty("tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in tasks.EnumerateArray())
                {
                    var task = new TodoTask
                    {
                        Id = ReadGuid(item, "id"),
                        Title = ReadString(item, "title"),
                        Project = ReadString(item, "project"),
                        Category = ReadString(item, "category"),
                        Notes = ReadString(item, "notes"),
                        StartDate = ReadDate(item, "start_date"),
                        DueDate = ReadDate(item, "due_date"),
                        ReminderAt = ReadDateTime(item, "reminder_at"),
                        ReminderSent = ReadBool(item, "reminder_sent", false),
                        Status = ReadStatus(ReadString(item, "status")),
                        Priority = ReadPriority(ReadString(item, "priority")),
                        Progress = ReadInt(item, "progress", 0),
                        StepTotal = ReadInt(item, "step_total", 0),
                        ShowOnWidget = ReadBool(item, "show_on_widget", true),
                        CreatedAt = ReadDateTime(item, "created_at") ?? DateTime.Now,
                        UpdatedAt = ReadDateTime(item, "updated_at") ?? DateTime.Now
                    };
                    task.StepCurrent = ReadInt(item, "step_current", 0);
                    task.Normalize();
                    state.Tasks.Add(task);
                }
            }

            if (root.TryGetProperty("shortcuts", out var shortcuts) && shortcuts.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in shortcuts.EnumerateArray())
                {
                    state.Shortcuts.Add(new QuickShortcut
                    {
                        Id = ReadGuid(item, "id"),
                        Name = ReadString(item, "name"),
                        Target = ReadString(item, "target"),
                        Icon = ReadString(item, "icon", "↗"),
                        CreatedAt = ReadDateTime(item, "created_at") ?? DateTime.Now
                    });
                }
            }

            if (root.TryGetProperty("notes", out var notes) && notes.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in notes.EnumerateArray())
                {
                    var position = item.TryGetProperty("position", out var rawPosition) && rawPosition.ValueKind == JsonValueKind.Array
                        ? rawPosition.EnumerateArray().Select(value => value.TryGetDouble(out var number) ? number : 0).Take(2).ToArray()
                        : [];
                    state.Notes.Add(new StickyNote
                    {
                        Id = ReadGuid(item, "id"),
                        Title = ReadString(item, "title", "提醒"),
                        Content = ReadString(item, "content"),
                        Color = ReadString(item, "color", "#FFF4B8"),
                        DesktopVisible = ReadBool(item, "desktop_visible", true),
                        PinOnTop = ReadBool(item, "pin_on_top", true),
                        HasSavedPosition = position.Length == 2,
                        DesktopLeft = position.Length == 2 ? position[0] : 0,
                        DesktopTop = position.Length == 2 ? position[1] : 0,
                        CreatedAt = ReadDateTime(item, "created_at") ?? DateTime.Now,
                        UpdatedAt = ReadDateTime(item, "updated_at") ?? DateTime.Now
                    });
                }
            }

            if (root.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Object)
            {
                var position = settings.TryGetProperty("widget_position", out var rawPosition) && rawPosition.ValueKind == JsonValueKind.Array
                    ? rawPosition.EnumerateArray().Select(value => value.TryGetDouble(out var number) ? number : 0).Take(2).ToArray()
                    : [];
                state.Settings.WidgetVisible = ReadBool(settings, "widget_visible", true);
                state.Settings.WidgetLocked = ReadBool(settings, "widget_locked", false);
                state.Settings.WidgetLeft = position.Length == 2 ? position[0] : 72;
                state.Settings.WidgetTop = position.Length == 2 ? position[1] : 120;
                var portableBackgroundOpacity = ReadInt(settings, "widget_background_opacity", 68);
                var portableContentOpacity = ReadInt(settings, "widget_content_opacity", 100);
                state.Settings.BackgroundOpacityPercent = portableBackgroundOpacity == 0 ? 0 : Math.Max(65, portableBackgroundOpacity);
                state.Settings.ContentOpacityPercent = Math.Max(90, portableContentOpacity);
                state.Settings.TextOpacityPercent = ReadInt(settings, "widget_text_opacity", 100);
                state.Settings.WidgetOpacityPercent = state.Settings.ContentOpacityPercent;
                state.Settings.WidgetTheme = ReadString(settings, "widget_theme", "light") switch
                {
                    "dark" => "ink",
                    "ocean" => "ocean",
                    "violet" => "violet",
                    _ => "ink"
                };
                state.Settings.WidgetTextColor = ReadString(
                    settings,
                    "widget_text_color",
                    ReadString(settings, "widgetTextColor", "ice"));
                state.Settings.WidgetCustomTextColor = ReadString(
                    settings,
                    "widget_custom_text_color",
                    ReadString(settings, "widgetCustomTextColor", "#F2F7F7"));
                state.Settings.WidgetSummaryVisible = ReadBool(settings, "widget_summary_visible", true);
                state.Settings.WidgetView = ReadString(settings, "widget_view", "all");
                state.Settings.TaskSort = ReadString(settings, "task_sort", "smart");
                state.Settings.ShortcutsInitialized = ReadBool(settings, "widget_shortcuts_initialized", false);
                if (settings.TryGetProperty("widget_shortcut_ids", out var ids) && ids.ValueKind == JsonValueKind.Array)
                {
                    state.Settings.FavoriteShortcutIds = ids.EnumerateArray()
                        .Select(value => Guid.TryParse(value.GetString(), out var id) ? id : Guid.Empty)
                        .Where(id => id != Guid.Empty)
                        .ToList();
                }
            }

            state.Normalize();
            return state;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"旧版数据格式无效，已停止迁移并保留原文件：{PortableDataFilePath}", exception);
        }
    }

    private static string ReadString(JsonElement item, string name, string fallback = "")
        => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    private static bool ReadBool(JsonElement item, string name, bool fallback)
        => item.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;

    private static int ReadInt(JsonElement item, string name, int fallback)
        => item.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : fallback;

    private static Guid ReadGuid(JsonElement item, string name)
        => Guid.TryParse(ReadString(item, name), out var id) ? id : Guid.NewGuid();

    private static DateTime? ReadDate(JsonElement item, string name)
        => DateTime.TryParse(ReadString(item, name), out var value) ? value.Date : null;

    private static DateTime? ReadDateTime(JsonElement item, string name)
        => DateTime.TryParse(ReadString(item, name), out var value) ? value : null;

    private static TodoStatus ReadStatus(string value) => value switch
    {
        "进行中" => TodoStatus.InProgress,
        "已完成" => TodoStatus.Completed,
        "受阻" => TodoStatus.Blocked,
        _ => TodoStatus.NotStarted
    };

    private static TodoPriority ReadPriority(string value) => value switch
    {
        "低" => TodoPriority.Low,
        "高" => TodoPriority.High,
        "紧急" => TodoPriority.Urgent,
        _ => TodoPriority.Normal
    };
}
