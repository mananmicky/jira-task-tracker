using JiraTaskTracker.Core.DTOs;

namespace JiraTaskTracker.Core.Interfaces;

public interface IGitHubService
{
    Task<IReadOnlyList<GitHubPrDto>> FindPullRequestsByBranchAsync(string branchName, string token);
    Task<IReadOnlyList<GitHubPrDto>> GetReviewRequestedPRsAsync(string token, CancellationToken ct = default);
    Task<DateTime?> GetPrCreatedAtAsync(string owner, string repo, int prNumber, string token, CancellationToken ct = default);
}
