using JiraTaskTracker.Core.Models;

namespace JiraTaskTracker.Core.Interfaces;

public interface ITaskLogRepository
{
    Task<IEnumerable<TaskLog>> GetByTaskIdAsync(int taskId, CancellationToken ct = default);
    Task<TaskLog> CreateAsync(TaskLog log, CancellationToken ct = default);
    Task UpdateAsync(TaskLog log, CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
}
