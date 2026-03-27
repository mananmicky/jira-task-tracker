using JiraTaskTracker.Core.Interfaces;
using JiraTaskTracker.Core.Models;
using JiraTaskTracker.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JiraTaskTracker.Infrastructure.Repositories;

public sealed class ProjectRepository(AppDbContext db) : IProjectRepository
{
    public async Task<IEnumerable<Project>> GetByUserIdAsync(int userId, CancellationToken ct = default)
        => await db.Projects.Where(p => p.UserId == userId && p.IsActive).AsNoTracking().ToListAsync(ct);

    public async Task<Project?> GetByIdAsync(int id, CancellationToken ct = default)
        => await db.Projects.FindAsync([id], ct);

    public async Task<Project> CreateAsync(Project project, CancellationToken ct = default)
    {
        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);
        return project;
    }

    public async Task UpdateAsync(Project project, CancellationToken ct = default)
    {
        db.Projects.Update(project);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        var project = await db.Projects.FindAsync([id], ct);
        if (project is not null)
        {
            project.IsActive = false;
            await db.SaveChangesAsync(ct);
        }
    }
}
