namespace JiraTaskTracker.Core.Interfaces;

public interface IAiSummaryService
{
    /// <summary>Fetches a PR's file diffs from GitHub and returns an AI-generated bullet-point summary.</summary>
    Task<string> SummarizePrAsync(string prUrl, string gitHubToken, CancellationToken ct = default);
}
