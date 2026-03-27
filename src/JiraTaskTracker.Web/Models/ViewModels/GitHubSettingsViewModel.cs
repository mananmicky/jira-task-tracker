using System.ComponentModel.DataAnnotations;

namespace JiraTaskTracker.Web.Models.ViewModels;

public sealed class GitHubSettingsViewModel
{
    [Display(Name = "GitHub Personal Access Token")]
    public string GitHubToken { get; set; } = string.Empty;
}
