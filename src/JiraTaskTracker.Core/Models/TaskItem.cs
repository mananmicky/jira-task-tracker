namespace JiraTaskTracker.Core.Models;

public sealed class TaskItem
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int? ProjectId { get; set; }
    public string JiraId { get; set; } = string.Empty;       // e.g. PROJ-123
    public string Title { get; set; } = string.Empty;
    public string JiraStatus { get; set; } = string.Empty;
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    public string BranchVersion { get; set; } = string.Empty; // Jira Version field
    public string BranchName { get; set; } = string.Empty;    // Git branch name
    public string JiraUrl { get; set; } = string.Empty;
    public bool IsManualEntry { get; set; }
    public bool IsSelectedForToday { get; set; }
    public DateTime? SelectedAt { get; set; }
    public DateTime? TaskDate { get; set; }
    public int TimeHours { get; set; }
    public int TimeMinutes { get; set; }
    public string Notes { get; set; } = string.Empty;
    public string IssueType { get; set; } = string.Empty;  // Bug, Story, Task, etc.
    public bool IsAssignedToMe { get; set; } = true;
    public bool IsNew { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DueDate { get; set; }
    public int? SortOrder { get; set; }

    public User User { get; set; } = null!;
    public Project? Project { get; set; }
    public ICollection<TaskLog> TaskLogs { get; set; } = [];
    public ICollection<TaskDetail> TaskDetails { get; set; } = [];
    public ICollection<TaskPrLink> PrLinks { get; set; } = [];
}

public enum TaskPriority
{
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4
}
