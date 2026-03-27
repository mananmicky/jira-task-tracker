using System.ComponentModel.DataAnnotations;

namespace JiraTaskTracker.Web.Models.ViewModels;

public sealed class JiraSettingsViewModel
{
    [Required, Url]
    public string JiraBaseUrl { get; set; } = string.Empty;

    [Required]
    public string JiraApiToken { get; set; } = string.Empty;

    [Required]
    public string JiraAccountId { get; set; } = string.Empty;
}
