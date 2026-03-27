using JiraTaskTracker.Core.Interfaces;
using JiraTaskTracker.Infrastructure.BackgroundJobs;
using JiraTaskTracker.Infrastructure.Data;
using JiraTaskTracker.Infrastructure.Repositories;
using JiraTaskTracker.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace JiraTaskTracker.Infrastructure.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(configuration.GetConnectionString("DefaultConnection")));

        services.AddHttpClient("Jira")
            .ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(30));

        services.AddHttpClient("GitHub")
            .ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(30));

        services.AddHttpClient("Anthropic")
            .ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(60));

        services.AddScoped<ITaskRepository, TaskRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<ITaskLogRepository, TaskLogRepository>();
        services.AddScoped<IJiraService, JiraService>();
        services.AddScoped<IGitHubService, GitHubService>();
        services.AddScoped<ITaskPrLinkRepository, TaskPrLinkRepository>();
        services.AddScoped<IAiSummaryService, AiSummaryService>();
        services.AddScoped<ISyncService, SyncService>();

        services.AddHostedService<JiraSyncBackgroundService>();

        return services;
    }
}
