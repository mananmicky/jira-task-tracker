namespace JiraTaskTracker.Core.DTOs;

public sealed record JiraIssueDto(
    string Id,
    string Key,
    string Summary,
    string Status,
    string Priority,
    string? FixVersion,
    string? BranchName,
    string Url,
    DateTime? DueDate,
    string? IssueType = null
);

public sealed record JiraProjectDto(
    string Key,
    string Name
);
