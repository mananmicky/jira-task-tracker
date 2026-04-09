using JiraTaskTracker.Core.Interfaces;
using JiraTaskTracker.Core.Models;
using JiraTaskTracker.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JiraTaskTracker.Infrastructure.Repositories;

public sealed class TaskRepository(AppDbContext db) : ITaskRepository
{
    private static readonly string[] DoneStatuses = ["done", "closed", "resolved"];

    public async Task<IEnumerable<TaskItem>> GetTodayTasksAsync(int userId, CancellationToken ct = default)
        => await db.Tasks
            .Include(t => t.Project)
            .Where(t => t.UserId == userId
                     && !DoneStatuses.Contains(t.JiraStatus.ToLower())
                     && (t.IsAssignedToMe || t.IsManualEntry)
                     && (t.IsAssignedToMe
                         || t.TaskDate == null
                         || t.TaskDate.Value.Date >= DateTime.Today
                         || t.IsSelectedForToday))
            .OrderBy(t => t.SortOrder == null ? int.MaxValue : t.SortOrder)
            .ThenByDescending(t => t.IsSelectedForToday)
            .ThenBy(t => t.IsSelectedForToday ? (t.SelectedAt ?? DateTime.MaxValue) : DateTime.MaxValue)
            .ThenByDescending(t => t.Priority)
            .ThenBy(t => t.JiraId)
            .AsNoTracking()
            .ToListAsync(ct);

    public async Task<IEnumerable<TaskItem>> GetTasksByDateAsync(int userId, DateTime date, CancellationToken ct = default)
    {
        return await db.Tasks
            .Include(t => t.Project)
            .Where(t => t.UserId == userId && t.UpdatedAt.Date == date.Date)
            .OrderByDescending(t => t.Priority)
            .AsNoTracking()
            .ToListAsync(ct);
    }

    public async Task<IEnumerable<TaskItem>> GetRecentTasksAsync(int userId, DateTime from, DateTime to, CancellationToken ct = default)
    {
        return await db.Tasks
            .Include(t => t.Project)
            .Include(t => t.TaskLogs)
            .Where(t => t.UserId == userId
                     && t.TaskDate != null
                     && t.TaskDate.Value.Date >= from.Date
                     && t.TaskDate.Value.Date <= to.Date)
            .OrderByDescending(t => t.TaskDate)
            .ThenByDescending(t => t.Priority)
            .AsNoTracking()
            .ToListAsync(ct);
    }

    public async Task<TaskItem?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        return await db.Tasks
            .Include(t => t.Project)
            .Include(t => t.TaskLogs.OrderByDescending(l => l.LogDate))
            .Include(t => t.TaskDetails)
            .FirstOrDefaultAsync(t => t.Id == id, ct);
    }

    public async Task<TaskItem?> GetByJiraIdAsync(string jiraId, int userId, CancellationToken ct = default)
    {
        return await db.Tasks.FirstOrDefaultAsync(t => t.JiraId == jiraId && t.UserId == userId, ct);
    }

    public async Task<TaskItem> CreateAsync(TaskItem task, CancellationToken ct = default)
    {
        task.CreatedAt = DateTime.UtcNow;
        task.UpdatedAt = DateTime.UtcNow;
        db.Tasks.Add(task);
        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task UpdateAsync(TaskItem task, CancellationToken ct = default)
    {
        task.UpdatedAt = DateTime.UtcNow;
        db.Tasks.Update(task);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        var task = await db.Tasks.FindAsync([id], ct);
        if (task is not null)
        {
            db.Tasks.Remove(task);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<bool> HasTasksBeforeAsync(int userId, DateTime before, CancellationToken ct = default)
        => await db.Tasks.AnyAsync(
            t => t.UserId == userId && t.TaskDate != null && t.TaskDate.Value.Date < before.Date, ct);

    public async Task ReorderTasksAsync(int userId, IEnumerable<int> orderedTaskIds, CancellationToken ct = default)
    {
        var ids = orderedTaskIds.ToList();
        var tasks = await db.Tasks
            .Where(t => t.UserId == userId && ids.Contains(t.Id))
            .ToListAsync(ct);
        for (int i = 0; i < ids.Count; i++)
        {
            var task = tasks.FirstOrDefault(t => t.Id == ids[i]);
            if (task is not null)
                task.SortOrder = i + 1;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task UpsertFromJiraAsync(IEnumerable<TaskItem> tasks, int userId, CancellationToken ct = default)
    {
        var taskList = tasks.ToList();
        var syncedJiraIds = taskList.Select(t => t.JiraId).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var incoming in taskList)
        {
            var existing = await db.Tasks.FirstOrDefaultAsync(
                t => t.JiraId == incoming.JiraId && t.UserId == userId, ct);

            if (existing is null)
            {
                incoming.UserId = userId;
                incoming.IsAssignedToMe = true;
                // Only flag as new if the task is actively open — done/closed tasks
                // imported for the first time (e.g. after a JQL filter change) are not
                // actionable new assignments and should not trigger a notification.
                incoming.IsNew = !DoneStatuses.Contains(incoming.JiraStatus.ToLower());
                incoming.CreatedAt = DateTime.UtcNow;
                incoming.UpdatedAt = DateTime.UtcNow;
                db.Tasks.Add(incoming);
            }
            else if (!existing.IsSelectedForToday)
            {
                existing.JiraStatus = incoming.JiraStatus;
                existing.Title = incoming.Title;
                existing.BranchVersion = incoming.BranchVersion;
                existing.BranchName = incoming.BranchName;
                existing.JiraUrl = incoming.JiraUrl;
                existing.DueDate = incoming.DueDate;
                existing.IssueType = incoming.IssueType;
                existing.IsAssignedToMe = true;
                existing.UpdatedAt = DateTime.UtcNow;
                db.Tasks.Update(existing);
            }
            else
            {
                // Task is currently selected — only update display fields; preserve all workflow state.
                existing.JiraStatus = incoming.JiraStatus;
                existing.Title = incoming.Title;
                existing.BranchVersion = incoming.BranchVersion;
                existing.IsAssignedToMe = true;
                existing.UpdatedAt = DateTime.UtcNow;
                db.Tasks.Update(existing);
            }
        }

        // Mark tasks no longer returned by Jira (unassigned or reassigned away).
        // Skip tasks selected for today — user may have completed them and Jira moved them away mid-day.
        var staleIds = await db.Tasks
            .Where(t => t.UserId == userId
                     && t.IsAssignedToMe
                     && !t.IsSelectedForToday
                     && !syncedJiraIds.Contains(t.JiraId))
            .Select(t => t.JiraId)
            .ToListAsync(ct);

        if (staleIds.Count > 0)
        {
            await db.Tasks
                .Where(t => t.UserId == userId && staleIds.Contains(t.JiraId))
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.IsAssignedToMe, false), ct);
        }

        await db.SaveChangesAsync(ct);
    }
}
