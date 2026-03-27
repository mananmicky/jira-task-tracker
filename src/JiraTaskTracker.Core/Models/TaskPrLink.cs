namespace JiraTaskTracker.Core.Models;

public sealed class TaskPrLink
{
    public int Id { get; set; }
    public int TaskItemId { get; set; }
    public string Url { get; set; } = string.Empty;
    public string RepoName { get; set; } = string.Empty;
    public int PrNumber { get; set; }
    public string CommentAuthor { get; set; } = string.Empty;
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PrCreatedAt { get; set; }

    public TaskItem TaskItem { get; set; } = null!;
}
