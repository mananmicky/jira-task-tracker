using JiraTaskTracker.Core.DTOs;
using JiraTaskTracker.Core.Models;

namespace JiraTaskTracker.Core.Interfaces;

public interface IJiraService
{
    Task<IEnumerable<JiraIssueDto>> GetTodayAssignedIssuesAsync(User user, CancellationToken ct = default);
    Task<JiraIssueDto?> GetIssueAsync(string jiraId, User user, CancellationToken ct = default);
    Task<IEnumerable<JiraProjectDto>> GetProjectsAsync(User user, CancellationToken ct = default);
    Task<bool> TestConnectionAsync(User user, CancellationToken ct = default);
    Task<(string AccountId, string DisplayName, string Email)?> GetCurrentUserAsync(User user, CancellationToken ct = default);
    Task<IReadOnlyList<JiraPrLinkDto>> GetCommentPrLinksAsync(string jiraId, User user, CancellationToken ct = default);
    Task<IReadOnlyList<JiraWorklogDto>> GetWorklogsAsync(string jiraId, User user, CancellationToken ct = default);
    Task<IEnumerable<JiraIssueDto>> SearchIssuesAsync(string query, User user, CancellationToken ct = default);
}
