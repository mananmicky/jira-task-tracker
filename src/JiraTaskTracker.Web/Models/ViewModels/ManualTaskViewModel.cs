using System.ComponentModel.DataAnnotations;
using JiraTaskTracker.Core.Models;

namespace JiraTaskTracker.Web.Models.ViewModels;

public sealed class ManualTaskViewModel
{
    [Required, MaxLength(50)]
    public string JiraId { get; set; } = string.Empty;

    [Required, MaxLength(500)]
    public string Title { get; set; } = string.Empty;

    public string JiraUrl { get; set; } = string.Empty;
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    public string BranchVersion { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public int? ProjectId { get; set; }
}
