using JiraTaskTracker.Core.Models;

namespace JiraTaskTracker.Web.Models.ViewModels;

public sealed class TaskListViewModel
{
    public IEnumerable<TaskItem> Tasks { get; init; } = [];
    public DateTime DisplayDate { get; init; } = DateTime.Today;
    public DateTime? LastSyncedAt { get; init; }
    public bool SyncInProgress { get; set; }
    public IReadOnlyList<(DateTime Date, IReadOnlyList<TaskItem> Tasks)> RecentGroups { get; init; } = [];
    public int HistoryPage { get; init; } = 1;
    public bool HasOlderHistory { get; init; }
}
