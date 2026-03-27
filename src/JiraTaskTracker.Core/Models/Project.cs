namespace JiraTaskTracker.Core.Models;

public sealed class Project
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string JiraProjectKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public ICollection<TaskItem> Tasks { get; set; } = [];
}
