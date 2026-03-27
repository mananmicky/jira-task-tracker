using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using JiraTaskTracker.Core.Interfaces;
using Microsoft.Extensions.Configuration;

namespace JiraTaskTracker.Infrastructure.Services;

public sealed class AiSummaryService(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration) : IAiSummaryService
{
    private static readonly Regex PrUrlRegex =
        new(@"github\.com/([^/]+)/([^/]+)/pull/(\d+)", RegexOptions.IgnoreCase);

    public async Task<string> SummarizePrAsync(string prUrl, string gitHubToken, CancellationToken ct = default)
    {
        var match = PrUrlRegex.Match(prUrl);
        if (!match.Success)
            return "Could not parse PR URL.";

        var owner = match.Groups[1].Value;
        var repo = match.Groups[2].Value;
        var prNumber = match.Groups[3].Value;

        var ghClient = httpClientFactory.CreateClient("GitHub");
        ghClient.DefaultRequestHeaders.Clear();
        ghClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {gitHubToken}");
        ghClient.DefaultRequestHeaders.Add("User-Agent", "JiraTaskTracker");
        ghClient.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");

        // Try to build context: prefer file diffs, fall back to Copilot review comments
        string context;
        var filesResp = await ghClient.GetAsync(
            $"https://api.github.com/repos/{owner}/{repo}/pulls/{prNumber}/files?per_page=50", ct);

        if (filesResp.IsSuccessStatusCode)
        {
            context = await BuildDiffContextAsync(filesResp, ct);
        }
        else
        {
            // Fall back: read review comments, prioritising Copilot's review
            var fallback = await BuildReviewContextAsync(ghClient, owner, repo, prNumber, ct);
            if (string.IsNullOrEmpty(fallback))
            {
                var hint = (int)filesResp.StatusCode == 403
                    ? "GitHub token may lack 'repo' scope for private repositories. "
                    : string.Empty;
                return $"{hint}Could not fetch PR files (HTTP {(int)filesResp.StatusCode}) and no review comments found.";
            }
            context = fallback;
        }

        var apiKey = configuration["Anthropic:ApiKey"];
        if (string.IsNullOrEmpty(apiKey))
            return "Anthropic API key is not configured. Add Anthropic:ApiKey to appsettings.json.";

        var prompt = $"""
            You are a code reviewer. Summarize the following pull request information in concise bullet points.
            Focus on: what changed, why it matters, and any notable patterns or issues.
            Keep the summary short — 5 to 8 bullets maximum.

            PR: {prUrl}

            {context}
            """;

        return await CallAnthropicAsync(prompt, apiKey, ct);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private static async Task<string> BuildDiffContextAsync(HttpResponseMessage filesResp, CancellationToken ct)
    {
        var filesJson = await filesResp.Content.ReadAsStringAsync(ct);
        using var filesDoc = JsonDocument.Parse(filesJson);

        var sb = new StringBuilder();
        foreach (var file in filesDoc.RootElement.EnumerateArray())
        {
            var filename = file.TryGetProperty("filename", out var fn) ? fn.GetString() : "unknown";
            var status = file.TryGetProperty("status", out var st) ? st.GetString() : "";
            var additions = file.TryGetProperty("additions", out var add) ? add.GetInt32() : 0;
            var deletions = file.TryGetProperty("deletions", out var del) ? del.GetInt32() : 0;
            var patch = file.TryGetProperty("patch", out var p) ? p.GetString() : "";

            sb.AppendLine($"File: {filename} [{status}] +{additions} -{deletions}");
            if (!string.IsNullOrEmpty(patch))
            {
                var truncated = patch.Length > 800 ? patch[..800] + "\n... (truncated)" : patch;
                sb.AppendLine(truncated);
            }
            sb.AppendLine();
        }

        var result = sb.ToString();
        if (result.Length > 12000)
            result = result[..12000] + "\n... (diff truncated)";
        return result;
    }

    private static async Task<string> BuildReviewContextAsync(
        HttpClient ghClient, string owner, string repo, string prNumber, CancellationToken ct)
    {
        var sb = new StringBuilder();

        // 1. Issue comments (regular PR comments — where Copilot posts its overview)
        var issueCommentsResp = await ghClient.GetAsync(
            $"https://api.github.com/repos/{owner}/{repo}/issues/{prNumber}/comments?per_page=100", ct);
        if (issueCommentsResp.IsSuccessStatusCode)
        {
            var json = await issueCommentsResp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            foreach (var comment in doc.RootElement.EnumerateArray())
            {
                var login = comment.TryGetProperty("user", out var u) && u.TryGetProperty("login", out var l)
                    ? l.GetString() ?? "unknown" : "unknown";
                var body = comment.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(body)) continue;

                // Prioritise Copilot comments
                var isCopilot = login.Contains("copilot", StringComparison.OrdinalIgnoreCase);
                if (isCopilot)
                    sb.Insert(0, $"=== Copilot Code Review ===\n{body}\n\n");
                else
                    sb.AppendLine($"--- Comment by {login} ---\n{body}\n");
            }
        }

        // 2. Formal GitHub reviews + their inline comments
        var reviewsResp = await ghClient.GetAsync(
            $"https://api.github.com/repos/{owner}/{repo}/pulls/{prNumber}/reviews?per_page=100", ct);
        if (reviewsResp.IsSuccessStatusCode)
        {
            var reviewsJson = await reviewsResp.Content.ReadAsStringAsync(ct);
            using var reviewsDoc = JsonDocument.Parse(reviewsJson);

            var reviews = reviewsDoc.RootElement.EnumerateArray()
                .OrderByDescending(r =>
                {
                    var login = r.TryGetProperty("user", out var u) && u.TryGetProperty("login", out var l)
                        ? l.GetString() ?? "" : "";
                    return login.Contains("copilot", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                })
                .ToList();

            foreach (var review in reviews)
            {
                if (sb.Length > 10000) break;
                var login = review.TryGetProperty("user", out var u) && u.TryGetProperty("login", out var l)
                    ? l.GetString() : "unknown";
                var state = review.TryGetProperty("state", out var s) ? s.GetString() : "";
                var body = review.TryGetProperty("body", out var b) ? b.GetString() : "";
                var reviewId = review.TryGetProperty("id", out var rid) ? rid.GetInt64() : 0;

                sb.AppendLine($"--- Review by {login} [{state}] ---");
                if (!string.IsNullOrWhiteSpace(body)) sb.AppendLine(body);

                if (reviewId > 0)
                {
                    var commentsResp = await ghClient.GetAsync(
                        $"https://api.github.com/repos/{owner}/{repo}/pulls/{prNumber}/reviews/{reviewId}/comments?per_page=100", ct);
                    if (commentsResp.IsSuccessStatusCode)
                    {
                        var commentsJson = await commentsResp.Content.ReadAsStringAsync(ct);
                        using var commentsDoc = JsonDocument.Parse(commentsJson);
                        foreach (var comment in commentsDoc.RootElement.EnumerateArray())
                        {
                            var path = comment.TryGetProperty("path", out var pa) ? pa.GetString() : "";
                            var commentBody = comment.TryGetProperty("body", out var cb) ? cb.GetString() : "";
                            if (!string.IsNullOrWhiteSpace(commentBody))
                                sb.AppendLine($"  [{path}] {commentBody}");
                        }
                    }
                }
                sb.AppendLine();
            }
        }

        // 3. Inline review comments (code-line comments from all reviewers)
        var inlineResp = await ghClient.GetAsync(
            $"https://api.github.com/repos/{owner}/{repo}/pulls/{prNumber}/comments?per_page=100", ct);
        if (inlineResp.IsSuccessStatusCode)
        {
            var inlineJson = await inlineResp.Content.ReadAsStringAsync(ct);
            using var inlineDoc = JsonDocument.Parse(inlineJson);
            sb.AppendLine("--- Inline Code Comments ---");
            foreach (var comment in inlineDoc.RootElement.EnumerateArray())
            {
                if (sb.Length > 12000) break;
                var login = comment.TryGetProperty("user", out var u) && u.TryGetProperty("login", out var l)
                    ? l.GetString() ?? "unknown" : "unknown";
                var path = comment.TryGetProperty("path", out var pa) ? pa.GetString() : "";
                var body = comment.TryGetProperty("body", out var cb) ? cb.GetString() : "";
                if (!string.IsNullOrWhiteSpace(body))
                    sb.AppendLine($"  [{path}] {login}: {body}");
            }
        }

        return sb.ToString();
    }

    private async Task<string> CallAnthropicAsync(string prompt, string apiKey, CancellationToken ct)
    {
        var requestBody = JsonSerializer.Serialize(new
        {
            model = "claude-sonnet-4-6",
            max_tokens = 512,
            messages = new[] { new { role = "user", content = prompt } }
        });

        var anthropicClient = httpClientFactory.CreateClient("Anthropic");
        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");
        request.Content = new StringContent(requestBody, Encoding.UTF8, "application/json");

        var aiResp = await anthropicClient.SendAsync(request, ct);
        if (!aiResp.IsSuccessStatusCode)
        {
            var err = await aiResp.Content.ReadAsStringAsync(ct);
            return $"AI summarization failed (HTTP {(int)aiResp.StatusCode}): {err[..Math.Min(200, err.Length)]}";
        }

        var aiJson = await aiResp.Content.ReadAsStringAsync(ct);
        using var aiDoc = JsonDocument.Parse(aiJson);
        return aiDoc.RootElement
            .GetProperty("content")[0]
            .GetProperty("text")
            .GetString() ?? "No summary returned.";
    }
}
