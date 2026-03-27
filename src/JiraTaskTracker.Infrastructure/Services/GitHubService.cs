using System.Net.Http.Json;
using System.Text.Json.Serialization;
using JiraTaskTracker.Core.DTOs;
using JiraTaskTracker.Core.Interfaces;

namespace JiraTaskTracker.Infrastructure.Services;

public sealed class GitHubService(IHttpClientFactory httpClientFactory) : IGitHubService
{
    private const string Org = "fullsteam-cps";

    public async Task<IReadOnlyList<GitHubPrDto>> FindPullRequestsByBranchAsync(string branchName, string token)
    {
        var client = httpClientFactory.CreateClient("GitHub");
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {token}");
        client.DefaultRequestHeaders.Add("User-Agent", "JiraTaskTracker");
        client.DefaultRequestHeaders.Add("Accept", "application/vnd.github.v3+json");

        var query = Uri.EscapeDataString($"head:{branchName} is:pr org:{Org}");
        var response = await client.GetFromJsonAsync<GitHubSearchResponse>(
            $"https://api.github.com/search/issues?q={query}&per_page=50");

        if (response?.Items is null) return [];

        return response.Items.Select(item => new GitHubPrDto
        {
            Title = item.Title,
            HtmlUrl = item.HtmlUrl,
            State = item.State,
            Number = item.Number,
            RepositoryName = ExtractRepoName(item.RepositoryUrl),
            CreatedAt = item.CreatedAt
        }).ToList();
    }

    public async Task<IReadOnlyList<GitHubPrDto>> GetReviewRequestedPRsAsync(string token, CancellationToken ct = default)
    {
        var client = httpClientFactory.CreateClient("GitHub");
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {token}");
        client.DefaultRequestHeaders.Add("User-Agent", "JiraTaskTracker");
        client.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");

        var query = Uri.EscapeDataString("is:open is:pr review-requested:@me");
        var response = await client.GetFromJsonAsync<GitHubSearchResponse>(
            $"https://api.github.com/search/issues?q={query}&per_page=50&sort=updated&order=desc", ct);

        if (response?.Items is null) return [];

        return response.Items.Select(item => new GitHubPrDto
        {
            Title = item.Title,
            HtmlUrl = item.HtmlUrl,
            State = item.State,
            Number = item.Number,
            RepositoryName = ExtractRepoName(item.RepositoryUrl),
            CreatedAt = item.CreatedAt
        }).ToList();
    }

    public async Task<DateTime?> GetPrCreatedAtAsync(string owner, string repo, int prNumber, string token, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GitHub");
            client.DefaultRequestHeaders.Clear();
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {token}");
            client.DefaultRequestHeaders.Add("User-Agent", "JiraTaskTracker");
            client.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");

            var pr = await client.GetFromJsonAsync<GitHubPrDetail>(
                $"https://api.github.com/repos/{owner}/{repo}/pulls/{prNumber}", ct);
            return pr?.CreatedAt;
        }
        catch
        {
            return null;
        }
    }

    private static string ExtractRepoName(string? repositoryUrl)
    {
        if (string.IsNullOrEmpty(repositoryUrl)) return "Unknown";
        return repositoryUrl.Split('/').LastOrDefault() ?? "Unknown";
    }
}

// Internal JSON models for GitHub Search API response
file sealed class GitHubSearchResponse
{
    [JsonPropertyName("items")]
    public List<GitHubSearchItem>? Items { get; init; }
}

file sealed class GitHubSearchItem
{
    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("html_url")]
    public string HtmlUrl { get; init; } = string.Empty;

    [JsonPropertyName("state")]
    public string State { get; init; } = string.Empty;

    [JsonPropertyName("number")]
    public int Number { get; init; }

    [JsonPropertyName("repository_url")]
    public string? RepositoryUrl { get; init; }

    [JsonPropertyName("created_at")]
    public DateTime? CreatedAt { get; init; }
}

file sealed class GitHubPrDetail
{
    [JsonPropertyName("created_at")]
    public DateTime? CreatedAt { get; init; }
}
