using JiraTaskTracker.Core.Interfaces;
using JiraTaskTracker.Core.Models;
using JiraTaskTracker.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JiraTaskTracker.Infrastructure.Repositories;

public sealed class TaskLogRepository(AppDbContext db) : ITaskLogRepository
{
    public async Task<IEnumerable<TaskLog>> GetByTaskIdAsync(int taskId, CancellationToken ct = default)
        => await db.TaskLogs
            .Where(l => l.TaskItemId == taskId)
            .OrderByDescending(l => l.LogDate)
            .AsNoTracking()
            .ToListAsync(ct);

    public async Task<TaskLog> CreateAsync(TaskLog log, CancellationToken ct = default)
    {
        log.CreatedAt = DateTime.UtcNow;
        db.TaskLogs.Add(log);
        await db.SaveChangesAsync(ct);
        return log;
    }

    public async Task UpdateAsync(TaskLog log, CancellationToken ct = default)
    {
        db.TaskLogs.Update(log);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        var log = await db.TaskLogs.FindAsync([id], ct);
        if (log is not null)
        {
            db.TaskLogs.Remove(log);
            await db.SaveChangesAsync(ct);
        }
    }
}
