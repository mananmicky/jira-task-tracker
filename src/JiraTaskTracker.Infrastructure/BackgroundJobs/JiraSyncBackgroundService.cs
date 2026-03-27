using JiraTaskTracker.Core.Interfaces;
using JiraTaskTracker.Core.Models;
using JiraTaskTracker.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JiraTaskTracker.Infrastructure.BackgroundJobs;

public sealed class JiraSyncBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<JiraSyncBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan SyncInterval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Jira Sync Background Service started");

        // Wait a bit before first sync to allow app to fully start
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            await SyncAllUsersAsync(stoppingToken);
            await Task.Delay(SyncInterval, stoppingToken);
        }
    }

    private async Task SyncAllUsersAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var syncService = scope.ServiceProvider.GetRequiredService<ISyncService>();

            var userIds = await db.Users
                .Where(u => !string.IsNullOrEmpty(u.JiraBaseUrl) && !string.IsNullOrEmpty(u.JiraApiToken))
                .Select(u => u.Id)
                .ToListAsync(ct);

            logger.LogInformation("Starting hourly sync for {Count} users", userIds.Count);

            foreach (var userId in userIds)
            {
                try
                {
                    var result = await syncService.SyncTodayTasksAsync(userId, SyncTrigger.Automatic, ct);
                    if (!result.Success)
                        logger.LogWarning("Sync failed for user {UserId}: {Error}", userId, result.ErrorMessage);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Unhandled error syncing user {UserId}", userId);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Background sync loop failed");
        }
    }
}
