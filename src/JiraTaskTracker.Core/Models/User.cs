namespace JiraTaskTracker.Core.Models;

public sealed class User
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string JiraBaseUrl { get; set; } = string.Empty;
    public string JiraApiToken { get; set; } = string.Empty;
    public string JiraAccountId { get; set; } = string.Empty;
    public string GitHubToken { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }

    public ICollection<Project> Projects { get; set; } = [];
    public ICollection<TaskItem> Tasks { get; set; } = [];
}
