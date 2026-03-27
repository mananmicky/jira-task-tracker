namespace JiraTaskTracker.Core.DTOs;

public sealed class JiraPrLinkDto
{
    public string Url { get; init; } = string.Empty;
    public string RepoName { get; init; } = string.Empty;
    public int PrNumber { get; init; }
    public string CommentAuthor { get; init; } = string.Empty;
}
