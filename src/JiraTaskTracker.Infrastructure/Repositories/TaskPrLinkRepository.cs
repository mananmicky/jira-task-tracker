using JiraTaskTracker.Core.Interfaces;
using JiraTaskTracker.Core.Models;
using JiraTaskTracker.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JiraTaskTracker.Infrastructure.Repositories;

public sealed class TaskPrLinkRepository(AppDbContext db) : ITaskPrLinkRepository
{
    public async Task<IReadOnlyList<TaskPrLink>> GetByTaskIdAsync(int taskItemId, CancellationToken ct = default)
    {
        return await db.TaskPrLinks
            .Where(p => p.TaskItemId == taskItemId)
            .OrderBy(p => p.AddedAt)
            .AsNoTracking()
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<TaskPrLink>> UpsertRangeAsync(int taskItemId, IReadOnlyList<TaskPrLink> links, CancellationToken ct = default)
    {
        var existingUrls = await db.TaskPrLinks
            .Where(p => p.TaskItemId == taskItemId)
            .Select(p => p.Url.ToLower())
            .ToHashSetAsync(ct);

        foreach (var link in links)
        {
            if (existingUrls.Contains(link.Url.ToLower())) continue;

            link.TaskItemId = taskItemId;
            link.AddedAt = DateTime.UtcNow;
            db.TaskPrLinks.Add(link);
        }

        await db.SaveChangesAsync(ct);

        return await GetByTaskIdAsync(taskItemId, ct);
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        var link = await db.TaskPrLinks.FindAsync([id], ct);
        if (link is not null)
        {
            db.TaskPrLinks.Remove(link);
            await db.SaveChangesAsync(ct);
        }
    }
}
