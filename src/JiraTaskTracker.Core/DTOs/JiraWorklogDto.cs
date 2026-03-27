namespace JiraTaskTracker.Core.DTOs;

public sealed record JiraWorklogDto(
    string Author,
    string AuthorAccountId,
    DateTime Started,
    int TimeSpentSeconds,
    string Comment);
