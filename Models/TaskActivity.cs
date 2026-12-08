using System.Text.Json.Serialization;

namespace DeskTodoWidget.Models;

public sealed class TaskActivity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TaskId { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Title { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    [JsonIgnore] public string Summary => $"{Timestamp:yyyy/M/d HH:mm} · {Action}";
}
