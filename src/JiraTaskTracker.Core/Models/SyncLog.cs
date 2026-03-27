namespace JiraTaskTracker.Core.Models;

public sealed class SyncLog
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public DateTime SyncedAt { get; set; } = DateTime.UtcNow;
    public bool IsSuccess { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
    public int TasksSynced { get; set; }
    public SyncTrigger Trigger { get; set; }

    public User User { get; set; } = null!;
}

public enum SyncTrigger
{
    Automatic = 0,
    Manual = 1
}
