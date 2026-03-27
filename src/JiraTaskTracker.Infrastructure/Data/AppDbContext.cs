using JiraTaskTracker.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace JiraTaskTracker.Infrastructure.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<TaskLog> TaskLogs => Set<TaskLog>();
    public DbSet<TaskDetail> TaskDetails => Set<TaskDetail>();
    public DbSet<SyncLog> SyncLogs => Set<SyncLog>();
    public DbSet<TaskPrLink> TaskPrLinks => Set<TaskPrLink>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Username).IsUnique();
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Username).HasMaxLength(100).IsRequired();
            e.Property(x => x.Email).HasMaxLength(200).IsRequired();
            e.Property(x => x.JiraBaseUrl).HasMaxLength(500);
            e.Property(x => x.JiraApiToken).HasMaxLength(500);
            e.Property(x => x.JiraAccountId).HasMaxLength(200);
            e.Property(x => x.GitHubToken).HasMaxLength(200);
        });

        modelBuilder.Entity<Project>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.JiraProjectKey).HasMaxLength(50).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.HasOne(x => x.User).WithMany(x => x.Projects).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TaskItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.JiraId, x.UserId }).IsUnique();
            e.Property(x => x.JiraId).HasMaxLength(50).IsRequired();
            e.Property(x => x.Title).HasMaxLength(500).IsRequired();
            e.Property(x => x.JiraStatus).HasMaxLength(100);
            e.Property(x => x.BranchVersion).HasMaxLength(200);
            e.Property(x => x.BranchName).HasMaxLength(300);
            e.Property(x => x.JiraUrl).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.IssueType).HasMaxLength(100).HasDefaultValue(string.Empty);
            e.Property(x => x.IsAssignedToMe).HasDefaultValue(true);
            e.Property(x => x.Priority).HasConversion<int>();
            e.Property(x => x.SelectedAt).IsRequired(false);
            e.HasOne(x => x.User).WithMany(x => x.Tasks).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Project).WithMany(x => x.Tasks).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.SetNull).IsRequired(false);
        });

        modelBuilder.Entity<TaskLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Note).HasMaxLength(2000);
            e.Property(x => x.WorkDone).HasMaxLength(2000);
            e.HasOne(x => x.TaskItem).WithMany(x => x.TaskLogs).HasForeignKey(x => x.TaskItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TaskDetail>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne(x => x.TaskItem).WithMany(x => x.TaskDetails).HasForeignKey(x => x.TaskItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SyncLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ErrorMessage).HasMaxLength(1000);
            e.Property(x => x.Trigger).HasConversion<int>();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TaskPrLink>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Url).HasMaxLength(1000).IsRequired();
            e.Property(x => x.RepoName).HasMaxLength(200);
            e.Property(x => x.CommentAuthor).HasMaxLength(200);
            e.HasIndex(x => new { x.TaskItemId, x.Url }).IsUnique();
            e.HasOne(x => x.TaskItem).WithMany(x => x.PrLinks).HasForeignKey(x => x.TaskItemId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
