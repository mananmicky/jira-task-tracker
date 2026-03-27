using JiraTaskTracker.Core.Models;

namespace JiraTaskTracker.Core.Interfaces;

public interface IProjectRepository
{
    Task<IEnumerable<Project>> GetByUserIdAsync(int userId, CancellationToken ct = default);
    Task<Project?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<Project> CreateAsync(Project project, CancellationToken ct = default);
    Task UpdateAsync(Project project, CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
}
