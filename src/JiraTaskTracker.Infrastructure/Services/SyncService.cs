using JiraTaskTracker.Core.Interfaces;
using JiraTaskTracker.Core.Models;
using JiraTaskTracker.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace JiraTaskTracker.Infrastructure.Services;

public sealed class SyncService(
    IJiraService jiraService,
    ITaskRepository taskRepository,
    AppDbContext db,
    ILogger<SyncService> logger) : ISyncService
{
    public async Task<SyncResult> SyncTodayTasksAsync(int userId, SyncTrigger trigger, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null)
            return new SyncResult(false, 0, "User not found");

        if (string.IsNullOrEmpty(user.JiraBaseUrl) || string.IsNullOrEmpty(user.JiraApiToken))
            return new SyncResult(false, 0, "Jira credentials not configured");

        try
        {
            logger.LogInformation("Starting Jira sync for user {UserId}, trigger: {Trigger}", userId, trigger);

            var jiraIssues = await jiraService.GetTodayAssignedIssuesAsync(user, ct);
            var issueList = jiraIssues.ToList();

            // Map DTOs to TaskItem entities
            var tasks = issueList.Select(i => new TaskItem
            {
                JiraId = i.Key,
                Title = i.Summary,
                JiraStatus = i.Status,
                Priority = MapPriority(i.Priority),
                BranchVersion = i.FixVersion ?? string.Empty,
                BranchName = i.BranchName ?? string.Empty,
                JiraUrl = i.Url,
                DueDate = i.DueDate,
                IssueType = i.IssueType ?? string.Empty
            }).ToList();

            await taskRepository.UpsertFromJiraAsync(tasks, userId, ct);

            var syncLog = new SyncLog
            {
                UserId = userId,
                SyncedAt = DateTime.UtcNow,
                IsSuccess = true,
                TasksSynced = issueList.Count,
                Trigger = trigger
            };
            db.SyncLogs.Add(syncLog);
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Sync completed: {Count} tasks for user {UserId}", issueList.Count, userId);
            return new SyncResult(true, issueList.Count);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Sync failed for user {UserId}", userId);

            var syncLog = new SyncLog
            {
                UserId = userId,
                SyncedAt = DateTime.UtcNow,
                IsSuccess = false,
                ErrorMessage = ex.Message,
                Trigger = trigger
            };
            db.SyncLogs.Add(syncLog);
            await db.SaveChangesAsync(ct);

            return new SyncResult(false, 0, ex.Message);
        }
    }

    public async Task<SyncResult> RefreshStatusesAsync(int userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null)
            return new SyncResult(false, 0, "User not found");

        if (string.IsNullOrEmpty(user.JiraBaseUrl) || string.IsNullOrEmpty(user.JiraApiToken))
            return new SyncResult(false, 0, "Jira credentials not configured");

        try
        {
            var tasks = await taskRepository.GetTodayTasksAsync(userId, ct);
            var taskList = tasks.ToList();

            int updated = 0;
            foreach (var task in taskList)
            {
                var issue = await jiraService.GetIssueAsync(task.JiraId, user, ct);
                if (issue is null) continue;

                task.JiraStatus = issue.Status;
                task.Title = issue.Summary;
                task.Priority = MapPriority(issue.Priority);
                task.BranchName = issue.BranchName ?? task.BranchName;
                await taskRepository.UpdateAsync(task, ct);
                updated++;
            }

            logger.LogInformation("Status refresh completed: {Count} tasks updated for user {UserId}", updated, userId);
            return new SyncResult(true, updated);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Status refresh failed for user {UserId}", userId);
            return new SyncResult(false, 0, ex.Message);
        }
    }

    private static TaskPriority MapPriority(string jiraPriority) => jiraPriority.ToLowerInvariant() switch
    {
        "highest" or "critical" or "blocker" => TaskPriority.Critical,
        "high" => TaskPriority.High,
        "low" or "lowest" or "trivial" => TaskPriority.Low,
        _ => TaskPriority.Medium
    };
}
