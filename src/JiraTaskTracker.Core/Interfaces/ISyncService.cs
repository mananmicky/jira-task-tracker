using JiraTaskTracker.Core.Models;

namespace JiraTaskTracker.Core.Interfaces;

public interface ISyncService
{
    Task<SyncResult> SyncTodayTasksAsync(int userId, SyncTrigger trigger, CancellationToken ct = default);
    Task<SyncResult> RefreshStatusesAsync(int userId, CancellationToken ct = default);
}

public sealed record SyncResult(bool Success, int TasksSynced, string? ErrorMessage = null);
