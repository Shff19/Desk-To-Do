using System.Text.Json.Nodes;

namespace DeskTodoWidget.JobKernel;

/// <summary>
/// Schema 5 keeps personal todos, notes, shortcuts, reminders and drafts,
/// and adds jobs, append-only events and an intake queue.
/// Older todos are never promoted into jobs.
/// </summary>
public static class JobSchema
{
    public const int Current = 5;
    public const string FutureMessage = "数据来自较新的版本，请升级应用后再打开。";

    static readonly string[] PersonalKeys =
    [
        "tasks", "notes", "shortcuts", "quickDraft", "inlineDrafts",
        "reminderInbox", "dueReminderDeliveries", "taskActivities"
    ];

    public static string MigrateJson(string json)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(json);
        }
        catch (System.Text.Json.JsonException)
        {
            throw;
        }

        if (parsed is not JsonObject root)
            throw new System.Text.Json.JsonException("数据文件不包含有效的工作区。");

        var schema = 0;
        if (root["schemaVersion"] is JsonValue schemaValue)
        {
            if (!schemaValue.TryGetValue<int>(out schema))
                throw new System.Text.Json.JsonException("schemaVersion 不是整数。");
            if (schema > Current)
                throw new InvalidDataException(FutureMessage);
        }

        JsonObject personal;
        if (root["personal"] is null)
        {
            personal = new JsonObject();
            root["personal"] = personal;
        }
        else if (root["personal"] is JsonObject existing)
        {
            personal = existing;
        }
        else
        {
            throw new System.Text.Json.JsonException("personal 必须是对象。");
        }

        foreach (var key in PersonalKeys)
        {
            if (root[key] is not JsonNode existingValue)
                continue;
            var slot = personal[key];
            var replaceEmpty = schema < Current && IsEmptySlot(slot);
            if (slot is null || replaceEmpty)
            {
                if (personal.ContainsKey(key))
                    personal.Remove(key);
                personal[key] = existingValue.DeepClone();
            }
            root.Remove(key);
        }

        foreach (var arrayKey in new[] { "jobs", "events", "intake" })
        {
            if (root[arrayKey] is null)
                root[arrayKey] = new JsonArray();
            else if (root[arrayKey] is not JsonArray)
                throw new System.Text.Json.JsonException($"{arrayKey} 必须是数组。");
        }
        root["schemaVersion"] = Current;
        return root.ToJsonString();
    }

    static bool IsEmptySlot(JsonNode? slot)
        => slot is JsonArray array && array.Count == 0
           || slot is JsonObject obj && obj.Count == 0;
}
