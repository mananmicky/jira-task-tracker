using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using JiraTaskTracker.Core.DTOs;
using JiraTaskTracker.Core.Interfaces;
using JiraTaskTracker.Core.Models;
using Microsoft.Extensions.Logging;

namespace JiraTaskTracker.Infrastructure.Services;

public sealed class JiraService(IHttpClientFactory httpClientFactory, ILogger<JiraService> logger) : IJiraService
{
    public async Task<IEnumerable<JiraIssueDto>> GetTodayAssignedIssuesAsync(User user, CancellationToken ct = default)
    {
        var client = CreateClient(user);

        // Use explicit account ID when available, fall back to currentUser()
        var assignee = string.IsNullOrWhiteSpace(user.JiraAccountId)
            ? "currentUser()"
            : $"\"{user.JiraAccountId}\"";

        var jql = Uri.EscapeDataString(
            $"assignee = {assignee} ORDER BY priority ASC, updated DESC");

        var response = await client.GetAsync(
            $"rest/api/3/search/jql?jql={jql}&maxResults=200&fields=summary,status,priority,fixVersions,issuetype", ct);

        if (!response.IsSuccessStatusCode)
        {
            var err = await response.Content.ReadAsStringAsync(ct);
            logger.LogError("Jira search failed ({Status}) for user {UserId}: {Error}",
                (int)response.StatusCode, user.Id, err);
            throw new InvalidOperationException(
                $"Jira returned {(int)response.StatusCode}. Check your credentials and Account ID in Settings → Jira.");
        }

        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);

        return doc.RootElement
            .GetProperty("issues")
            .EnumerateArray()
            .Select(i => MapToDto(i, user.JiraBaseUrl))
            .ToList();
    }

    public async Task<JiraIssueDto?> GetIssueAsync(string jiraId, User user, CancellationToken ct = default)
    {
        try
        {
            var client = CreateClient(user);
            var response = await client.GetAsync(
                $"rest/api/3/issue/{jiraId}?fields=summary,status,priority,fixVersions,issuetype", ct);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            return MapToDto(doc.RootElement, user.JiraBaseUrl);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch Jira issue {JiraId}", jiraId);
            return null;
        }
    }

    public async Task<IEnumerable<JiraProjectDto>> GetProjectsAsync(User user, CancellationToken ct = default)
    {
        try
        {
            var client = CreateClient(user);
            var response = await client.GetAsync("rest/api/3/project?maxResults=100", ct);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);

            return doc.RootElement.EnumerateArray()
                .Select(p => new JiraProjectDto(
                    p.GetProperty("key").GetString() ?? string.Empty,
                    p.GetProperty("name").GetString() ?? string.Empty))
                .ToList();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch Jira projects");
            return [];
        }
    }

    public async Task<bool> TestConnectionAsync(User user, CancellationToken ct = default)
    {
        try
        {
            var client = CreateClient(user);
            var response = await client.GetAsync("rest/api/3/myself", ct);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<(string AccountId, string DisplayName, string Email)?> GetCurrentUserAsync(User user, CancellationToken ct = default)
    {
        try
        {
            var client = CreateClient(user);
            var response = await client.GetAsync("rest/api/3/myself", ct);
            if (!response.IsSuccessStatusCode) return null;

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var accountId = root.TryGetProperty("accountId", out var aid) ? aid.GetString() ?? "" : "";
            var displayName = root.TryGetProperty("displayName", out var dn) ? dn.GetString() ?? "" : "";
            var email = root.TryGetProperty("emailAddress", out var em) ? em.GetString() ?? "" : "";

            return (accountId, displayName, email);
        }
        catch
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<JiraPrLinkDto>> GetCommentPrLinksAsync(string jiraId, User user, CancellationToken ct = default)
    {
        try
        {
            var client = CreateClient(user);
            var response = await client.GetAsync($"rest/api/3/issue/{jiraId}/comment?maxResults=100", ct);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("comments", out var comments))
                return [];

            // Pattern: https://github.com/{org}/{repo}/pull/{number}
            var prPattern = new Regex(
                @"https://github\.com/[A-Za-z0-9_.\-]+/[A-Za-z0-9_.\-]+/pull/(\d+)",
                RegexOptions.IgnoreCase);

            // Deduplicate by URL; first comment author mentioning it wins
            var found = new Dictionary<string, JiraPrLinkDto>(StringComparer.OrdinalIgnoreCase);

            foreach (var comment in comments.EnumerateArray())
            {
                var author = comment.TryGetProperty("author", out var a) &&
                             a.TryGetProperty("displayName", out var dn)
                    ? dn.GetString() ?? "Unknown"
                    : "Unknown";

                if (!comment.TryGetProperty("body", out var body)) continue;

                var strings = new List<string>();
                ExtractAdfStrings(body, strings);

                foreach (var text in strings)
                {
                    foreach (Match match in prPattern.Matches(text))
                    {
                        // Strip trailing punctuation that may have been swept in
                        var url = match.Value.TrimEnd('.', ',', ')', ']', '>');
                        if (found.ContainsKey(url)) continue;

                        var segments = url.Split('/');
                        var repoName = segments.Length >= 5 ? segments[^3] : "Unknown";
                        if (!int.TryParse(match.Groups[1].Value, out var prNum)) continue;

                        found[url] = new JiraPrLinkDto
                        {
                            Url = url,
                            RepoName = repoName,
                            PrNumber = prNum,
                            CommentAuthor = author
                        };
                    }
                }
            }

            return [.. found.Values];
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch comments for Jira issue {JiraId}", jiraId);
            return [];
        }
    }

    public async Task<IReadOnlyList<JiraWorklogDto>> GetWorklogsAsync(string jiraId, User user, CancellationToken ct = default)
    {
        try
        {
            var client = CreateClient(user);
            var response = await client.GetAsync($"rest/api/3/issue/{jiraId}/worklog?maxResults=100", ct);
            if (!response.IsSuccessStatusCode) return [];

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("worklogs", out var worklogs)) return [];

            var result = new List<JiraWorklogDto>();
            foreach (var wl in worklogs.EnumerateArray())
            {
                var author = wl.TryGetProperty("author", out var a) && a.TryGetProperty("displayName", out var dn)
                    ? dn.GetString() ?? "Unknown" : "Unknown";
                var authorAccountId = a.ValueKind == JsonValueKind.Object && a.TryGetProperty("accountId", out var aid)
                    ? aid.GetString() ?? string.Empty : string.Empty;
                var started = DateTime.MinValue;
                if (wl.TryGetProperty("started", out var s) && s.ValueKind == JsonValueKind.String)
                    DateTime.TryParse(s.GetString(), out started);
                var seconds = wl.TryGetProperty("timeSpentSeconds", out var ts) ? ts.GetInt32() : 0;
                string comment = "";
                if (wl.TryGetProperty("comment", out var commentNode))
                {
                    var lines = new List<string>();
                    ExtractAdfLines(commentNode, lines);
                    comment = string.Join("\n", lines.Where(x => !string.IsNullOrWhiteSpace(x)));
                }
                result.Add(new JiraWorklogDto(author, authorAccountId, started, seconds, comment));
            }
            return result;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch worklogs for Jira issue {JiraId}", jiraId);
            return [];
        }
    }

    /// <summary>
    /// Recursively walks an Atlassian Document Format (ADF) node and collects all string
    /// values that could contain GitHub URLs — text nodes, href/url attributes (inlineCard,
    /// blockCard, link marks).
    /// </summary>
    private static void ExtractAdfStrings(JsonElement node, List<string> results)
    {
        if (node.ValueKind != JsonValueKind.Object) return;

        // Plain text node
        if (node.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
        {
            var s = text.GetString();
            if (!string.IsNullOrEmpty(s)) results.Add(s);
        }

        // attrs.url  (inlineCard / blockCard)
        // attrs.href (link mark)
        if (node.TryGetProperty("attrs", out var attrs) && attrs.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in new[] { "url", "href" })
            {
                if (attrs.TryGetProperty(prop, out var urlProp) && urlProp.ValueKind == JsonValueKind.String)
                {
                    var s = urlProp.GetString();
                    if (!string.IsNullOrEmpty(s)) results.Add(s);
                }
            }
        }

        // Recurse into content[]
        if (node.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            foreach (var child in content.EnumerateArray())
                ExtractAdfStrings(child, results);

        // Recurse into marks[]
        if (node.TryGetProperty("marks", out var marks) && marks.ValueKind == JsonValueKind.Array)
            foreach (var mark in marks.EnumerateArray())
                ExtractAdfStrings(mark, results);
    }

    /// <summary>
    /// Walks an ADF node and produces one string per paragraph / list-item so that
    /// bullet lists and multi-paragraph comments keep their visual structure.
    /// Each list item is prefixed with "- "; plain paragraphs are returned as-is.
    /// </summary>
    private static void ExtractAdfLines(JsonElement node, List<string> lines)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        var nodeType = node.TryGetProperty("type", out var t) ? t.GetString() : null;

        switch (nodeType)
        {
            case "doc":
                if (node.TryGetProperty("content", out var dc))
                    foreach (var child in dc.EnumerateArray())
                        ExtractAdfLines(child, lines);
                break;

            case "paragraph":
                var paraTexts = new List<string>();
                if (node.TryGetProperty("content", out var pc))
                    foreach (var child in pc.EnumerateArray())
                        CollectAdfText(child, paraTexts);
                var para = string.Join("", paraTexts).Trim();
                if (!string.IsNullOrEmpty(para)) lines.Add(para);
                break;

            case "bulletList":
            case "orderedList":
                if (node.TryGetProperty("content", out var lc))
                    foreach (var listChild in lc.EnumerateArray())
                        ExtractAdfLines(listChild, lines);
                break;

            case "listItem":
                var itemTexts = new List<string>();
                if (node.TryGetProperty("content", out var ic))
                    foreach (var child in ic.EnumerateArray())
                    {
                        if (child.TryGetProperty("content", out var cc))
                            foreach (var t2 in cc.EnumerateArray())
                                CollectAdfText(t2, itemTexts);
                    }
                var itemText = string.Join("", itemTexts).Trim();
                if (!string.IsNullOrEmpty(itemText)) lines.Add($"- {itemText}");
                break;

            default:
                if (node.TryGetProperty("content", out var fc))
                    foreach (var child in fc.EnumerateArray())
                        ExtractAdfLines(child, lines);
                break;
        }
    }

    private static void CollectAdfText(JsonElement node, List<string> texts)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        if (node.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
        {
            var s = t.GetString();
            if (!string.IsNullOrEmpty(s)) texts.Add(s);
        }
        if (node.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            foreach (var child in content.EnumerateArray())
                CollectAdfText(child, texts);
    }

    public async Task<IEnumerable<JiraIssueDto>> SearchIssuesAsync(string query, User user, CancellationToken ct = default)
    {
        try
        {
            var client = CreateClient(user);
            var encoded = Uri.EscapeDataString(query);
            var response = await client.GetAsync(
                $"rest/api/3/issue/picker?query={encoded}&showSubTasks=true&showSubTaskParent=true", ct);
            if (!response.IsSuccessStatusCode) return [];

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var results = new List<JiraIssueDto>();

            if (!doc.RootElement.TryGetProperty("sections", out var sections)) return [];

            foreach (var section in sections.EnumerateArray())
            {
                if (!section.TryGetProperty("issues", out var issues)) continue;
                foreach (var issue in issues.EnumerateArray())
                {
                    var key = issue.TryGetProperty("key", out var k) ? k.GetString() ?? string.Empty : string.Empty;
                    if (string.IsNullOrEmpty(key) || !seen.Add(key)) continue;

                    var summary = issue.TryGetProperty("summaryText", out var s) ? s.GetString() ?? string.Empty : string.Empty;
                    var url = $"{user.JiraBaseUrl.TrimEnd('/')}/browse/{key}";
                    results.Add(new JiraIssueDto(key, key, summary, string.Empty, string.Empty, null, null, url, null));
                }
            }

            return results;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to search Jira issues for query '{Query}'", query);
            return [];
        }
    }

    /// <summary>
    /// Generates a Git branch name: {jiraKey}-{title-in-lowercase-with-dashes}
    /// e.g. "V3-1570" + "Style Update Customer Information" → "V3-1570-style-update-customer-information"
    /// </summary>
    private static string BuildBranchName(string key, string summary)
    {
        if (string.IsNullOrWhiteSpace(summary)) return key.ToLowerInvariant();

        // Replace any character that is not a-z, 0-9 with a dash, then collapse/trim
        var slug = Regex.Replace(summary.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        return $"{key}-{slug}";
    }

    private HttpClient CreateClient(User user)
    {
        var client = httpClientFactory.CreateClient("Jira");
        var baseUrl = user.JiraBaseUrl.TrimEnd('/') + "/";
        client.BaseAddress = new Uri(baseUrl);

        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user.Email}:{user.JiraApiToken}"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    private static JiraIssueDto MapToDto(JsonElement issue, string baseUrl)
    {
        var key = issue.GetProperty("key").GetString() ?? string.Empty;
        var fields = issue.GetProperty("fields");

        var summary = fields.TryGetProperty("summary", out var s) ? s.GetString() ?? string.Empty : string.Empty;
        var status = fields.TryGetProperty("status", out var st) && st.TryGetProperty("name", out var stName)
            ? stName.GetString() ?? string.Empty : string.Empty;
        var priority = fields.TryGetProperty("priority", out var p) && p.TryGetProperty("name", out var pName)
            ? pName.GetString() ?? string.Empty : string.Empty;

        string? fixVersion = null;
        if (fields.TryGetProperty("fixVersions", out var fv) && fv.GetArrayLength() > 0)
            fixVersion = fv[0].TryGetProperty("name", out var fvName) ? fvName.GetString() : null;

        DateTime? dueDate = null;
        if (fields.TryGetProperty("duedate", out var dd) && dd.ValueKind != JsonValueKind.Null)
            dueDate = dd.TryGetDateTime(out var dt) ? dt : null;

        var issueType = fields.TryGetProperty("issuetype", out var it) && it.TryGetProperty("name", out var itName)
            ? itName.GetString() ?? string.Empty : string.Empty;

        var url = $"{baseUrl.TrimEnd('/')}/browse/{key}";
        var branchName = BuildBranchName(key, summary);

        return new JiraIssueDto(key, key, summary, status, priority, fixVersion, branchName, url, dueDate, issueType);
    }
}
