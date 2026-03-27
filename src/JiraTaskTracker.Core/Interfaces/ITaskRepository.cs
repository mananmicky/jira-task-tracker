using JiraTaskTracker.Core.Models;

namespace JiraTaskTracker.Core.Interfaces;

public interface ITaskRepository
{
    Task<IEnumerable<TaskItem>> GetTodayTasksAsync(int userId, CancellationToken ct = default);
    Task<IEnumerable<TaskItem>> GetTasksByDateAsync(int userId, DateTime date, CancellationToken ct = default);
    Task<IEnumerable<TaskItem>> GetRecentTasksAsync(int userId, DateTime from, DateTime to, CancellationToken ct = default);
    Task<TaskItem?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<TaskItem?> GetByJiraIdAsync(string jiraId, int userId, CancellationToken ct = default);
    Task<TaskItem> CreateAsync(TaskItem task, CancellationToken ct = default);
    Task UpdateAsync(TaskItem task, CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
    Task UpsertFromJiraAsync(IEnumerable<TaskItem> tasks, int userId, CancellationToken ct = default);
    Task<bool> HasTasksBeforeAsync(int userId, DateTime before, CancellationToken ct = default);
    Task ReorderTasksAsync(int userId, IEnumerable<int> orderedTaskIds, CancellationToken ct = default);
}
