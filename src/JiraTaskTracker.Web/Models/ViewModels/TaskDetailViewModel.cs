using JiraTaskTracker.Core.Models;

namespace JiraTaskTracker.Web.Models.ViewModels;

public sealed class TaskDetailViewModel
{
    public TaskItem Task { get; init; } = null!;
    public IEnumerable<TaskLog> Logs { get; init; } = [];
    public TaskDetail? Detail { get; init; }
    public AddLogViewModel NewLog { get; set; } = new();
    public IReadOnlyList<TaskPrLink> PrLinks { get; init; } = [];
}

public sealed class AddLogViewModel
{
    public int TaskItemId { get; set; }
    public string Note { get; set; } = string.Empty;
    public string WorkDone { get; set; } = string.Empty;
    public int TimeHours { get; set; }
    public int TimeMinutes { get; set; }
}
