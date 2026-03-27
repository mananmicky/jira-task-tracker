using JiraTaskTracker.Core.Models;

namespace JiraTaskTracker.Core.Interfaces;

public interface ITaskPrLinkRepository
{
    Task<IReadOnlyList<TaskPrLink>> GetByTaskIdAsync(int taskItemId, CancellationToken ct = default);
    Task<IReadOnlyList<TaskPrLink>> UpsertRangeAsync(int taskItemId, IReadOnlyList<TaskPrLink> links, CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
}
