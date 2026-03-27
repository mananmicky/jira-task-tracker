namespace JiraTaskTracker.Core.Models;

public sealed class TaskDetail
{
    public int Id { get; set; }
    public int TaskItemId { get; set; }
    public string AiSummary { get; set; } = string.Empty;
    public string CommitMessages { get; set; } = string.Empty;
    public DateTime? SummaryGeneratedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public TaskItem TaskItem { get; set; } = null!;
}
