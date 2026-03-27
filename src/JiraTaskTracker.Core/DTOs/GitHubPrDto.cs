namespace JiraTaskTracker.Core.DTOs;

public sealed class GitHubPrDto
{
    public string Title { get; init; } = string.Empty;
    public string HtmlUrl { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public int Number { get; init; }
    public string RepositoryName { get; init; } = string.Empty;
    public DateTime? CreatedAt { get; init; }
}
