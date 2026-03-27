namespace JiraTaskTracker.Core.Models;

public sealed class TaskLog
{
    public int Id { get; set; }
    public int TaskItemId { get; set; }
    public string Note { get; set; } = string.Empty;
    public string WorkDone { get; set; } = string.Empty;
    public int TimeHours { get; set; }
    public int TimeMinutes { get; set; }
    public DateTime LogDate { get; set; } = DateTime.UtcNow.Date;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public TaskItem TaskItem { get; set; } = null!;
}
