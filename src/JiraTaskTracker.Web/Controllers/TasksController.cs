using System.Security.Claims;
using System.Text.RegularExpressions;
using JiraTaskTracker.Core.Interfaces;
using JiraTaskTracker.Core.Models;
using JiraTaskTracker.Infrastructure.Data;
using JiraTaskTracker.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JiraTaskTracker.Web.Controllers;

[Authorize]
public sealed class TasksController(
    ITaskRepository taskRepository,
    ITaskLogRepository taskLogRepository,
    ISyncService syncService,
    IUserRepository userRepository,
    IJiraService jiraService,
    IGitHubService gitHubService,
    ITaskPrLinkRepository taskPrLinkRepository,
    IAiSummaryService aiSummaryService,
    AppDbContext db) : Controller
{
    private int CurrentUserId =>
        int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // GET /Tasks
    public async Task<IActionResult> Index()
    {
        var today = DateTime.Today;

        // Auto-reset selections from previous days so yesterday's tasks
        // appear in history but are not pre-checked for today.
        // Use SelectedAt (not TaskDate) so re-selected historical tasks — which keep
        // their original TaskDate — are not wiped out on the same day they are selected.
        var stale = await db.Tasks
            .Where(t => t.UserId == CurrentUserId
                     && t.IsSelectedForToday
                     && t.SelectedAt != null
                     && t.SelectedAt.Value.Date < today)
            .ToListAsync();
        if (stale.Count > 0)
        {
            foreach (var t in stale) t.IsSelectedForToday = false;
            await db.SaveChangesAsync();

            {
                // Preserve task-row time (TimeHours/TimeMinutes) as a TaskLog so it
                // shows correctly in history. Only create one if no log exists yet for
                // that date — avoids duplicating Jira-imported entries.
                foreach (var t in stale.Where(x => x.TaskDate.HasValue && (x.TimeHours > 0 || x.TimeMinutes > 0)))
                {
                    var taskDate = t.TaskDate!.Value.Date;
                    var hasLog = await db.TaskLogs
                        .AnyAsync(l => l.TaskItemId == t.Id && l.LogDate.Date == taskDate);
                    if (!hasLog)
                    {
                        await taskLogRepository.CreateAsync(new JiraTaskTracker.Core.Models.TaskLog
                        {
                            TaskItemId = t.Id,
                            Note = string.Empty,
                            WorkDone = string.Empty,
                            TimeHours = t.TimeHours,
                            TimeMinutes = t.TimeMinutes,
                            LogDate = taskDate
                        });
                    }
                }

                // Auto-import Jira worklogs for tasks that just moved to history.
                var currentUser = await userRepository.GetByIdAsync(CurrentUserId);
                if (currentUser != null &&
                    !string.IsNullOrEmpty(currentUser.JiraBaseUrl) &&
                    !string.IsNullOrEmpty(currentUser.JiraApiToken))
                {
                    foreach (var t in stale.Where(x => x.TaskDate.HasValue))
                        await AutoImportWorklogsAsync(t.Id, t.JiraId, t.TaskDate!.Value.Date, currentUser);
                }
            }
        }

        // Auto-sync on first visit of the day (no successful sync yet today)
        var lastSync = await db.SyncLogs
            .Where(s => s.UserId == CurrentUserId && s.IsSuccess)
            .OrderByDescending(s => s.SyncedAt)
            .Select(s => (DateTime?)s.SyncedAt)
            .FirstOrDefaultAsync();

        if (lastSync is null || lastSync.Value.Date < today)
        {
            await syncService.SyncTodayTasksAsync(CurrentUserId, SyncTrigger.Manual);
            lastSync = await db.SyncLogs
                .Where(s => s.UserId == CurrentUserId && s.IsSuccess)
                .OrderByDescending(s => s.SyncedAt)
                .Select(s => (DateTime?)s.SyncedAt)
                .FirstOrDefaultAsync();
        }

        var tasks = await taskRepository.GetTodayTasksAsync(CurrentUserId);

        // Show the past 7 calendar days (covers a full work week including last Friday).
        var recentTo   = today.AddDays(-1);
        var recentFrom = today.AddDays(-7);

        // Collect task IDs that have logs in range (primary) or TaskDate in range (fallback).
        var taskIdsFromLogs = await db.TaskLogs
            .Where(l => l.LogDate.Date >= recentFrom.Date && l.LogDate.Date <= recentTo.Date
                     && l.TaskItem.UserId == CurrentUserId)
            .Select(l => l.TaskItemId)
            .Distinct()
            .ToListAsync();

        var taskIdsFromDate = await db.Tasks
            .Where(t => t.UserId == CurrentUserId
                     && t.TaskDate != null
                     && t.TaskDate.Value.Date >= recentFrom.Date
                     && t.TaskDate.Value.Date <= recentTo.Date)
            .Select(t => t.Id)
            .ToListAsync();

        var allTaskIds = taskIdsFromLogs.Union(taskIdsFromDate).ToList();

        var allRecentTasks = await db.Tasks
            .Include(t => t.Project)
            .Include(t => t.TaskLogs)
            .Where(t => allTaskIds.Contains(t.Id))
            .AsNoTracking()
            .ToListAsync();

        // Group per calendar day: a task appears on each day it has logs (or its TaskDate).
        var recentGroups = Enumerable.Range(1, 7)
            .Select(d => today.AddDays(-d).Date)
            .Select(date => (
                Date: date,
                Tasks: (IReadOnlyList<TaskItem>)allRecentTasks
                    .Where(t => t.TaskLogs.Any(l => l.LogDate.Date == date)
                             || (t.TaskDate?.Date == date && !t.TaskLogs.Any(l => l.LogDate.Date == date)))
                    .OrderBy(t => t.SortOrder == null ? int.MaxValue : t.SortOrder)
                    .ThenByDescending(t => t.Priority)
                    .ToList()
            ))
            .Where(g => g.Tasks.Count > 0)
            .ToList();

        return View(new TaskListViewModel
        {
            Tasks = tasks,
            DisplayDate = today,
            LastSyncedAt = lastSync,
            RecentGroups = recentGroups
        });
    }

    // POST /Tasks/SyncAjax
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SyncAjax()
    {
        var result = await syncService.SyncTodayTasksAsync(CurrentUserId, SyncTrigger.Manual);
        if (!result.Success)
            return BadRequest(new { error = result.ErrorMessage });
        return Ok(new { synced = result.TasksSynced });
    }

    // GET /Tasks/Details/5
    public async Task<IActionResult> Details(int id)
    {
        var task = await taskRepository.GetByIdAsync(id);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var logs = await taskLogRepository.GetByTaskIdAsync(id);
        var detail = await db.TaskDetails.FirstOrDefaultAsync(d => d.TaskItemId == id);
        var prLinks = await taskPrLinkRepository.GetByTaskIdAsync(id);

        return View(new TaskDetailViewModel
        {
            Task = task,
            Logs = logs,
            Detail = detail,
            NewLog = new AddLogViewModel { TaskItemId = id },
            PrLinks = prLinks
        });
    }

    // GET /Tasks/Create
    [HttpGet]
    public IActionResult Create() => View(new ManualTaskViewModel());

    // POST /Tasks/Create
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ManualTaskViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var existing = await taskRepository.GetByJiraIdAsync(model.JiraId, CurrentUserId);
        if (existing is not null)
        {
            if (existing.IsAssignedToMe || existing.IsManualEntry)
            {
                ModelState.AddModelError(nameof(model.JiraId), "This Jira ID already exists.");
                return View(model);
            }

            // Task exists but is hidden — re-activate as manual entry
            existing.IsManualEntry = true;
            existing.Title = model.Title;
            if (!string.IsNullOrEmpty(model.JiraUrl)) existing.JiraUrl = model.JiraUrl;
            existing.Priority = model.Priority;
            existing.BranchVersion = model.BranchVersion ?? existing.BranchVersion;
            existing.BranchName = model.BranchName ?? existing.BranchName;
            existing.Notes = model.Notes ?? existing.Notes;
            await taskRepository.UpdateAsync(existing);
            TempData["Success"] = "Task re-added successfully.";
            return RedirectToAction(nameof(Index));
        }

        var task = new TaskItem
        {
            UserId = CurrentUserId,
            JiraId = model.JiraId,
            Title = model.Title,
            JiraUrl = model.JiraUrl,
            Priority = model.Priority,
            BranchVersion = model.BranchVersion,
            BranchName = model.BranchName,
            Notes = model.Notes,
            ProjectId = model.ProjectId,
            IsManualEntry = true,
            JiraStatus = "Pending"
        };

        await taskRepository.CreateAsync(task);
        TempData["Success"] = "Task added successfully.";
        return RedirectToAction(nameof(Index));
    }

    // POST /Tasks/AddLog
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddLog(AddLogViewModel model)
    {
        var task = await taskRepository.GetByIdAsync(model.TaskItemId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var log = new TaskLog
        {
            TaskItemId = model.TaskItemId,
            Note = model.Note,
            WorkDone = model.WorkDone,
            TimeHours = model.TimeHours,
            TimeMinutes = model.TimeMinutes,
            LogDate = DateTime.UtcNow.Date
        };

        await taskLogRepository.CreateAsync(log);
        TempData["Success"] = "Log entry added.";
        return RedirectToAction(nameof(Details), new { id = model.TaskItemId });
    }

    // POST /Tasks/UpdateTaskRow — AJAX inline update
    [HttpPost]
    public async Task<IActionResult> UpdateTaskRow([FromBody] UpdateTaskRowRequest req)
    {
        var task = await taskRepository.GetByIdAsync(req.Id);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        task.IsSelectedForToday = req.IsSelected;
        if (req.IsSelected)
        {
            task.SelectedAt = DateTime.Now;
            // Always stamp TaskDate to today so the task appears in today's history
            // after the next-day stale reset. Tasks that have logs on older dates
            // will still appear under those dates via TaskLogs; TaskDate just controls
            // which day the task falls back to when no log exists for a given day.
            task.TaskDate = DateTime.Today;
            task.Priority = req.Priority;
            task.TimeHours = req.TimeHours;
            task.TimeMinutes = req.TimeMinutes;
            if (req.Notes is not null) task.Notes = req.Notes;
            // Assign next sort position so tasks stack in selection order (unless manually reordered)
            if (task.SortOrder == null)
            {
                var maxOrder = await db.Tasks
                    .Where(t => t.UserId == CurrentUserId && t.SortOrder != null)
                    .MaxAsync(t => (int?)t.SortOrder) ?? 0;
                task.SortOrder = maxOrder + 1;
            }
        }
        else
        {
            task.SelectedAt = null;
            task.SortOrder = null;
            // Only clear TaskDate when removing a same-day selection.
            // Past-day tasks keep their TaskDate so they remain in history.
            if (task.TaskDate?.Date == DateTime.Today) task.TaskDate = null;
        }

        await taskRepository.UpdateAsync(task);
        return Ok(new { success = true });
    }

    // POST /Tasks/Delete/5 — full-page fallback (kept for safety)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        await RemoveTaskAsync(id);
        TempData["Success"] = "Task removed.";
        return RedirectToAction(nameof(Index));
    }

    // POST /Tasks/DeleteAjax/5 — AJAX: remove task without page reload
    [HttpPost]
    public async Task<IActionResult> DeleteAjax(int id)
    {
        var task = await taskRepository.GetByIdAsync(id);
        if (task is null || task.UserId != CurrentUserId) return NotFound();
        var label = $"{task.JiraId} – {task.Title}";
        await RemoveTaskAsync(id);
        return Ok(new { success = true, label });
    }

    private async Task RemoveTaskAsync(int id)
    {
        var task = await taskRepository.GetByIdAsync(id);
        if (task is null || task.UserId != CurrentUserId) return;

        // Has history date — deactivate instead of hard-delete so history entry is preserved
        if (task.TaskDate.HasValue && task.TaskDate.Value.Date < DateTime.Today)
        {
            task.IsManualEntry = false;
            task.IsAssignedToMe = false;
            task.IsSelectedForToday = false;
            task.SelectedAt = null;
            await taskRepository.UpdateAsync(task);
            return;
        }

        await taskRepository.DeleteAsync(id);
    }

    // GET /Tasks/LookupJira?input=PROJ-123 or ?input=https://.../browse/PROJ-123
    [HttpGet]
    public async Task<IActionResult> LookupJira(string input)
    {
        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Unauthorized();

        var jiraId = ExtractJiraId(input);
        if (string.IsNullOrEmpty(jiraId))
            return BadRequest(new { error = "Could not parse a Jira ID from the input." });

        var issue = await jiraService.GetIssueAsync(jiraId, user);
        if (issue is null)
            return NotFound(new { error = $"Issue '{jiraId}' not found in Jira. Check your Jira settings." });

        return Ok(new
        {
            jiraId = issue.Key,
            title = issue.Summary,
            jiraStatus = issue.Status,
            priority = issue.Priority,
            fixVersion = issue.FixVersion,
            branchName = issue.BranchName,
            jiraUrl = issue.Url,
            dueDate = issue.DueDate
        });
    }

    // POST /Tasks/QuickAdd
    [HttpPost]
    public async Task<IActionResult> QuickAdd([FromBody] QuickAddRequest req)
    {
        var existing = await taskRepository.GetByJiraIdAsync(req.JiraId, CurrentUserId);
        if (existing is not null)
        {
            // Conflict only when the task is currently visible in the open list
            bool isActiveManual = existing.IsManualEntry &&
                (existing.TaskDate == null || existing.TaskDate.Value.Date >= DateTime.Today || existing.IsSelectedForToday);
            if (existing.IsAssignedToMe || isActiveManual)
                return Conflict(new { error = "This Jira task is already in your list." });

            // Task is not currently visible (past history entry or deactivated) — re-activate.
            // Stamp TaskDate=Today so the task appears in today's history after the next-day stale reset.
            existing.IsManualEntry = true;
            existing.IsSelectedForToday = true;
            existing.SelectedAt = DateTime.Now;
            existing.TaskDate = DateTime.Today;
            existing.JiraStatus = req.JiraStatus;
            existing.Title = req.Title;
            existing.JiraUrl = req.JiraUrl;
            existing.Priority = MapPriority(req.Priority);
            existing.BranchVersion = req.FixVersion ?? existing.BranchVersion;
            existing.BranchName = req.BranchName ?? existing.BranchName;
            existing.DueDate = req.DueDate ?? existing.DueDate;
            await taskRepository.UpdateAsync(existing);
            return Ok(new { success = true, taskId = existing.Id });
        }

        var task = new TaskItem
        {
            UserId = CurrentUserId,
            JiraId = req.JiraId,
            Title = req.Title,
            JiraUrl = req.JiraUrl,
            JiraStatus = req.JiraStatus,
            Priority = MapPriority(req.Priority),
            BranchVersion = req.FixVersion ?? string.Empty,
            BranchName = req.BranchName ?? string.Empty,
            DueDate = req.DueDate,
            IsManualEntry = true
        };

        await taskRepository.CreateAsync(task);
        return Ok(new { success = true, taskId = task.Id });
    }

    // GET /Tasks/EditPartial/5
    [HttpGet]
    public async Task<IActionResult> EditPartial(int id)
    {
        var task = await taskRepository.GetByIdAsync(id);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var logs = await taskLogRepository.GetByTaskIdAsync(id);
        var detail = await db.TaskDetails.FirstOrDefaultAsync(d => d.TaskItemId == id);
        var prLinks = await taskPrLinkRepository.GetByTaskIdAsync(id);

        return PartialView("_TaskDetailPartial", new TaskDetailViewModel
        {
            Task = task,
            Logs = logs,
            Detail = detail,
            NewLog = new AddLogViewModel { TaskItemId = id },
            PrLinks = prLinks
        });
    }

    // POST /Tasks/SavePrLinks — AJAX: save detected PR links from Jira comments
    [HttpPost]
    public async Task<IActionResult> SavePrLinks([FromBody] SavePrLinksRequest req)
    {
        var task = await taskRepository.GetByIdAsync(req.TaskId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        var links = new List<TaskPrLink>();
        foreach (var l in req.Links)
        {
            DateTime? prCreatedAt = null;
            if (!string.IsNullOrEmpty(user?.GitHubToken))
            {
                var ownerMatch = System.Text.RegularExpressions.Regex.Match(
                    l.Url, @"github\.com/([^/]+)/([^/]+)/pull/(\d+)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (ownerMatch.Success)
                    prCreatedAt = await gitHubService.GetPrCreatedAtAsync(
                        ownerMatch.Groups[1].Value, ownerMatch.Groups[2].Value,
                        int.Parse(ownerMatch.Groups[3].Value), user.GitHubToken);
            }
            links.Add(new TaskPrLink
            {
                Url = l.Url, RepoName = l.RepoName,
                PrNumber = l.PrNumber, CommentAuthor = l.CommentAuthor,
                PrCreatedAt = prCreatedAt
            });
        }

        var saved = await taskPrLinkRepository.UpsertRangeAsync(req.TaskId, links);
        return Ok(saved);
    }

    // POST /Tasks/AddManualPrLink — AJAX: manually add a GitHub PR link
    [HttpPost]
    public async Task<IActionResult> AddManualPrLink([FromBody] AddManualPrLinkRequest req)
    {
        var task = await taskRepository.GetByIdAsync(req.TaskId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var prMatch = System.Text.RegularExpressions.Regex.Match(
            req.Url, @"github\.com/[^/]+/([^/]+)/pull/(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!prMatch.Success)
            return BadRequest(new { error = "Could not parse a GitHub PR URL." });

        var repoName = prMatch.Groups[1].Value;
        var prNumber = int.Parse(prMatch.Groups[2].Value);

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        DateTime? prCreatedAt = null;
        if (!string.IsNullOrEmpty(user?.GitHubToken))
        {
            var ownerMatch = System.Text.RegularExpressions.Regex.Match(
                req.Url, @"github\.com/([^/]+)/([^/]+)/pull/(\d+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (ownerMatch.Success)
                prCreatedAt = await gitHubService.GetPrCreatedAtAsync(
                    ownerMatch.Groups[1].Value, ownerMatch.Groups[2].Value,
                    int.Parse(ownerMatch.Groups[3].Value), user.GitHubToken);
        }

        var link = new JiraTaskTracker.Core.Models.TaskPrLink
        {
            TaskItemId = req.TaskId,
            Url = req.Url.Split('#')[0].TrimEnd('/'),
            RepoName = repoName,
            PrNumber = prNumber,
            CommentAuthor = "Manual",
            PrCreatedAt = prCreatedAt
        };

        var saved = await taskPrLinkRepository.UpsertRangeAsync(req.TaskId, [link]);
        return Ok(saved);
    }

    // POST /Tasks/RemovePrLink/5 — AJAX: remove a saved PR link
    [HttpPost]
    public async Task<IActionResult> RemovePrLink(int id)
    {
        var link = await db.TaskPrLinks
            .Include(p => p.TaskItem)
            .FirstOrDefaultAsync(p => p.Id == id);
        if (link is null || link.TaskItem.UserId != CurrentUserId) return NotFound();

        await taskPrLinkRepository.DeleteAsync(id);
        return Ok(new { success = true });
    }

    // GET /Tasks/GetJiraWorklogs?taskId=5&date=2026-03-27 — AJAX: fetch Jira worklogs for a given date
    [HttpGet]
    public async Task<IActionResult> GetJiraWorklogs(int taskId, string? date = null)
    {
        var task = await taskRepository.GetByIdAsync(taskId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Unauthorized();

        if (string.IsNullOrEmpty(user.JiraBaseUrl) || string.IsNullOrEmpty(user.JiraApiToken))
            return BadRequest(new { error = "Jira is not configured." });

        var targetDate = (DateTime.TryParse(date, out var parsedDate) ? parsedDate : DateTime.Today).Date;
        var worklogs = await jiraService.GetWorklogsAsync(task.JiraId, user);
        var todayLogs = worklogs
            .Where(w => w.Started.Date == targetDate &&
                        (string.IsNullOrEmpty(user.JiraAccountId) || w.AuthorAccountId == user.JiraAccountId))
            .Select(w => new {
                author = w.Author,
                started = w.Started.ToString("HH:mm"),
                hours = w.TimeSpentSeconds / 3600,
                minutes = (w.TimeSpentSeconds % 3600) / 60,
                comment = w.Comment
            }).ToList();
        return Ok(todayLogs);
    }

    // POST /Tasks/ImportJiraWorklogs — AJAX: save Jira worklogs for a given date to Work Log History
    [HttpPost]
    public async Task<IActionResult> ImportJiraWorklogs([FromBody] ImportJiraWorklogsRequest req)
    {
        var task = await taskRepository.GetByIdAsync(req.TaskId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Unauthorized();

        if (string.IsNullOrEmpty(user.JiraBaseUrl) || string.IsNullOrEmpty(user.JiraApiToken))
            return BadRequest(new { error = "Jira is not configured." });

        var targetDate = (DateTime.TryParse(req.Date, out var parsedDate) ? parsedDate : DateTime.Today).Date;
        var (added, logH, logM) = await AutoImportWorklogsAsync(req.TaskId, task.JiraId, targetDate, user);
        return Ok(new { added, logH, logM, date = targetDate.ToString("yyyy-MM-dd") });
    }

    // Shared worklog import logic — pulls Jira worklogs for a task/date and saves new ones.
    private async Task<(int added, int logH, int logM)> AutoImportWorklogsAsync(
        int taskItemId, string jiraId, DateTime date, Core.Models.User user)
    {
        try
        {
            var worklogs = await jiraService.GetWorklogsAsync(jiraId, user);
            var dateLogs = worklogs
                .Where(w => w.Started.Date == date &&
                            (string.IsNullOrEmpty(user.JiraAccountId) || w.AuthorAccountId == user.JiraAccountId))
                .ToList();

            var existingLogs = await db.TaskLogs
                .Where(l => l.TaskItemId == taskItemId && l.LogDate.Date == date)
                .ToListAsync();

            int added = 0;
            foreach (var wl in dateLogs)
            {
                var hours = wl.TimeSpentSeconds / 3600;
                var minutes = (wl.TimeSpentSeconds % 3600) / 60;
                var note = string.IsNullOrWhiteSpace(wl.Comment)
                    ? $"- [Jira] {wl.Author}"
                    : string.Join("\n", wl.Comment
                        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                        .Select(line => line.TrimStart().StartsWith("- ") ? line.TrimStart() : $"- {line.Trim()}"));

                var isDuplicate = existingLogs.Any(l =>
                    l.TimeHours == hours && l.TimeMinutes == minutes && l.Note == note);

                if (!isDuplicate)
                {
                    var log = new JiraTaskTracker.Core.Models.TaskLog
                    {
                        TaskItemId = taskItemId,
                        Note = note,
                        WorkDone = string.Empty,
                        TimeHours = hours,
                        TimeMinutes = minutes,
                        LogDate = date
                    };
                    await taskLogRepository.CreateAsync(log);
                    existingLogs.Add(log);
                    added++;
                }
            }

            var totalMinutes = existingLogs.Sum(l => l.TimeHours * 60 + l.TimeMinutes);
            return (added, totalMinutes / 60, totalMinutes % 60);
        }
        catch
        {
            return (0, 0, 0);
        }
    }

    // GET /Tasks/GetJiraPRs?taskId=5 — AJAX: extract GitHub PR links from Jira comments
    [HttpGet]
    public async Task<IActionResult> GetJiraPRs(int taskId)
    {
        var task = await taskRepository.GetByIdAsync(taskId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Unauthorized();

        if (string.IsNullOrEmpty(user.JiraBaseUrl) || string.IsNullOrEmpty(user.JiraApiToken))
            return BadRequest(new { error = "Jira is not configured. Please add your credentials in Settings → Jira." });

        var prs = await jiraService.GetCommentPrLinksAsync(task.JiraId, user);
        return Ok(prs);
    }

    // GET /Tasks/GetGitHubPRs?taskId=5 — AJAX: find GitHub PRs matching the task's branch name
    [HttpGet]
    public async Task<IActionResult> GetGitHubPRs(int taskId)
    {
        var task = await taskRepository.GetByIdAsync(taskId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        if (string.IsNullOrEmpty(task.BranchName))
            return BadRequest(new { error = "This task has no branch name configured." });

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Unauthorized();

        if (string.IsNullOrEmpty(user.GitHubToken))
            return BadRequest(new { error = "No GitHub token configured. Please add one in Settings → GitHub." });

        try
        {
            var prs = await gitHubService.FindPullRequestsByBranchAsync(task.BranchName, user.GitHubToken);
            return Ok(prs);
        }
        catch (HttpRequestException ex)
        {
            var msg = ex.StatusCode switch
            {
                System.Net.HttpStatusCode.Unauthorized  => "GitHub token is invalid or expired.",
                System.Net.HttpStatusCode.Forbidden     => "GitHub API rate limit reached or insufficient permissions.",
                System.Net.HttpStatusCode.UnprocessableEntity => "GitHub rejected the search query.",
                _ => $"GitHub API error: {(int?)ex.StatusCode}"
            };
            return BadRequest(new { error = msg });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = $"Failed to reach GitHub: {ex.Message}" });
        }
    }

    // POST /Tasks/AddLogModal (AJAX from edit modal)
    [HttpPost]
    public async Task<IActionResult> AddLogModal([FromBody] AddLogModalRequest req)
    {
        var task = await taskRepository.GetByIdAsync(req.TaskItemId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var logDate = req.LogDate.HasValue
            ? req.LogDate.Value.ToDateTime(TimeOnly.MinValue)
            : DateTime.Today;

        var log = new TaskLog
        {
            TaskItemId = req.TaskItemId,
            Note = req.Note,
            WorkDone = req.WorkDone,
            TimeHours = req.TimeHours,
            TimeMinutes = req.TimeMinutes,
            LogDate = logDate
        };

        await taskLogRepository.CreateAsync(log);

        var allLogsForDate = await db.TaskLogs
            .Where(l => l.TaskItemId == req.TaskItemId && l.LogDate.Date == logDate.Date)
            .ToListAsync();
        var totalMinutes = allLogsForDate.Sum(l => l.TimeHours * 60 + l.TimeMinutes);
        var logH = totalMinutes / 60;
        var logM = totalMinutes % 60;

        return Ok(new { success = true, logH, logM, date = logDate.ToString("yyyy-MM-dd") });
    }

    // GET /Tasks/GetLog/5 — AJAX: get a single log for inline editing
    [HttpGet]
    public async Task<IActionResult> GetLog(int id)
    {
        var log = await db.TaskLogs
            .Include(l => l.TaskItem)
            .FirstOrDefaultAsync(l => l.Id == id);
        if (log is null || log.TaskItem.UserId != CurrentUserId) return NotFound();

        return Ok(new
        {
            id = log.Id,
            note = log.Note,
            workDone = log.WorkDone,
            timeHours = log.TimeHours,
            timeMinutes = log.TimeMinutes,
            logDate = log.LogDate.ToString("yyyy-MM-dd")
        });
    }

    // POST /Tasks/UpdateLog — AJAX: update a work log entry
    [HttpPost]
    public async Task<IActionResult> UpdateLog([FromBody] UpdateLogRequest req)
    {
        var log = await db.TaskLogs
            .Include(l => l.TaskItem)
            .FirstOrDefaultAsync(l => l.Id == req.Id);
        if (log is null || log.TaskItem.UserId != CurrentUserId) return NotFound();

        log.Note = req.Note;
        log.WorkDone = req.WorkDone;
        log.TimeHours = req.TimeHours;
        log.TimeMinutes = req.TimeMinutes;

        await taskLogRepository.UpdateAsync(log);

        var allLogsAfterUpdate = await db.TaskLogs
            .Where(l => l.TaskItemId == log.TaskItemId && l.LogDate.Date == log.LogDate.Date)
            .ToListAsync();
        var totalMin = allLogsAfterUpdate.Sum(l => l.TimeHours * 60 + l.TimeMinutes);
        return Ok(new { success = true, logH = totalMin / 60, logM = totalMin % 60, date = log.LogDate.ToString("yyyy-MM-dd"), taskItemId = log.TaskItemId });
    }

    // POST /Tasks/DeleteLog/5 — AJAX: delete a work log entry
    [HttpPost]
    public async Task<IActionResult> DeleteLog(int id)
    {
        var log = await db.TaskLogs
            .Include(l => l.TaskItem)
            .FirstOrDefaultAsync(l => l.Id == id);
        if (log is null || log.TaskItem.UserId != CurrentUserId) return NotFound();

        var taskItemId = log.TaskItemId;
        var logDate = log.LogDate;
        await taskLogRepository.DeleteAsync(id);

        var remainingLogs = await db.TaskLogs
            .Where(l => l.TaskItemId == taskItemId && l.LogDate.Date == logDate.Date)
            .ToListAsync();
        var totalMin = remainingLogs.Sum(l => l.TimeHours * 60 + l.TimeMinutes);
        return Ok(new { success = true, logH = totalMin / 60, logM = totalMin % 60, date = logDate.ToString("yyyy-MM-dd"), taskItemId });
    }

    // GET /Tasks/GetReviewRequestedPRs — AJAX: get PRs where the current user is a requested reviewer
    [HttpGet]
    public async Task<IActionResult> GetReviewRequestedPRs()
    {
        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Unauthorized();

        if (string.IsNullOrEmpty(user.GitHubToken))
            return BadRequest(new { error = "No GitHub token configured. Please add one in Settings → GitHub." });

        var prs = await gitHubService.GetReviewRequestedPRsAsync(user.GitHubToken);
        return Ok(prs.Select(pr => new {
            title = pr.Title,
            url = pr.HtmlUrl,
            state = pr.State,
            number = pr.Number,
            repo = pr.RepositoryName
        }));
    }

    // POST /Tasks/QuickLog — AJAX: add a work log from the quick log modal
    [HttpPost]
    public async Task<IActionResult> QuickLog([FromBody] QuickLogRequest req)
    {
        var task = await taskRepository.GetByIdAsync(req.TaskId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var description = req.Description?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(description) && !description.StartsWith('-'))
            description = "- " + description;

        var log = new JiraTaskTracker.Core.Models.TaskLog
        {
            TaskItemId = req.TaskId,
            Note = description,
            WorkDone = string.Empty,
            TimeHours = req.TimeHours,
            TimeMinutes = req.TimeMinutes,
            LogDate = DateTime.UtcNow.Date
        };

        await taskLogRepository.CreateAsync(log);
        return Ok(new { success = true });
    }

    // POST /Tasks/SummarizePr — AJAX: AI summarize a PR's code changes
    [HttpPost]
    public async Task<IActionResult> SummarizePr([FromBody] SummarizePrRequest req)
    {
        var link = await db.TaskPrLinks
            .Include(p => p.TaskItem)
            .FirstOrDefaultAsync(p => p.Id == req.PrLinkId);
        if (link is null || link.TaskItem.UserId != CurrentUserId) return NotFound();

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Unauthorized();

        if (string.IsNullOrEmpty(user.GitHubToken))
            return BadRequest(new { error = "No GitHub token configured. Please add one in Settings → GitHub." });

        var summary = await aiSummaryService.SummarizePrAsync(link.Url, user.GitHubToken);
        return Ok(new { summary });
    }

    private static string ExtractJiraId(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        if (input.Contains("/browse/"))
        {
            var idx = input.IndexOf("/browse/") + "/browse/".Length;
            return input[idx..].Split('?', '#')[0].Trim();
        }
        // Match pattern like PROJ-123
        var match = Regex.Match(input.Trim(), @"^[A-Za-z]+-\d+$");
        return match.Success ? match.Value.ToUpperInvariant() : input.Trim().ToUpperInvariant();
    }

    private static TaskPriority MapPriority(string? priority) => priority?.ToLowerInvariant() switch
    {
        "highest" or "critical" => TaskPriority.Critical,
        "high" => TaskPriority.High,
        "low" or "lowest" => TaskPriority.Low,
        _ => TaskPriority.Medium
    };

    // GET /Tasks/GetTodayDescription?taskId=5
    [HttpGet]
    public async Task<IActionResult> GetTodayDescription(int taskId)
    {
        var task = await taskRepository.GetByIdAsync(taskId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var today = DateTime.Today;
        var lines = new List<string>();

        // Collect today's DB log notes
        var dbLogs = await db.TaskLogs
            .Where(l => l.TaskItemId == taskId && l.LogDate.Date == today)
            .OrderBy(l => l.CreatedAt)
            .ToListAsync();

        foreach (var log in dbLogs)
        {
            if (string.IsNullOrWhiteSpace(log.Note)) continue;
            foreach (var raw in log.Note.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var l = raw.Trim();
                if (!string.IsNullOrEmpty(l))
                    lines.Add(l.StartsWith("- ") ? l : $"- {l}");
            }
        }

        // Merge fresh Jira worklogs (deduplicated against what's already collected)
        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user != null && !string.IsNullOrEmpty(user.JiraBaseUrl) && !string.IsNullOrEmpty(user.JiraApiToken))
        {
            var worklogs = await jiraService.GetWorklogsAsync(task.JiraId, user);
            var todayLogs = worklogs
                .Where(w => w.Started.Date == today &&
                            (string.IsNullOrEmpty(user.JiraAccountId) || w.AuthorAccountId == user.JiraAccountId));

            foreach (var wl in todayLogs)
            {
                if (string.IsNullOrWhiteSpace(wl.Comment)) continue;
                foreach (var raw in wl.Comment.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var l = raw.Trim();
                    if (string.IsNullOrEmpty(l)) continue;
                    var bullet = l.StartsWith("- ") ? l : $"- {l}";
                    if (!lines.Contains(bullet))
                        lines.Add(bullet);
                }
            }
        }

        return Ok(new { lines });
    }

    // GET /Tasks/GetNewTasks — AJAX: return list of IsNew tasks for current user
    [HttpGet]
    public async Task<IActionResult> GetNewTasks()
    {
        var tasks = await db.Tasks
            .Where(t => t.UserId == CurrentUserId && t.IsNew)
            .Select(t => new { id = t.Id, jiraId = t.JiraId, title = t.Title, createdAt = t.CreatedAt })
            .ToListAsync();
        return Ok(tasks);
    }

    // GET /Tasks/GetRecentNotifications — AJAX: return 5 most recently added tasks for the bell dropdown.
    // Acknowledges IsNew on the returned set so a page reload never re-triggers stale alerts.
    [HttpGet]
    public async Task<IActionResult> GetRecentNotifications()
    {
        var tasks = await db.Tasks
            .Where(t => t.UserId == CurrentUserId)
            .OrderByDescending(t => t.CreatedAt)
            .Take(5)
            .ToListAsync();

        // Snapshot which tasks were new before clearing, so the UI can still badge them this open.
        var newIds = tasks.Where(t => t.IsNew).Select(t => t.Id).ToHashSet();
        if (newIds.Count > 0)
        {
            foreach (var t in tasks.Where(t => t.IsNew))
                t.IsNew = false;
            await db.SaveChangesAsync();
        }

        return Ok(tasks.Select(t => new
        {
            id       = t.Id,
            jiraId   = t.JiraId,
            title    = t.Title,
            createdAt = t.CreatedAt,
            isNew    = newIds.Contains(t.Id)
        }));
    }

    // POST /Tasks/AcknowledgeNewTask/5 — AJAX: clear IsNew flag
    [HttpPost]
    public async Task<IActionResult> AcknowledgeNewTask(int id)
    {
        var task = await db.Tasks.FindAsync(id);
        if (task is null || task.UserId != CurrentUserId) return NotFound();
        task.IsNew = false;
        await db.SaveChangesAsync();
        return Ok(new { success = true });
    }

    // POST /Tasks/AcknowledgeAllNewTasks — AJAX: clear IsNew for all new tasks (called when bell is opened)
    [HttpPost]
    public async Task<IActionResult> AcknowledgeAllNewTasks()
    {
        await db.Tasks
            .Where(t => t.UserId == CurrentUserId && t.IsNew)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.IsNew, false));
        return Ok(new { success = true });
    }

    // POST /Tasks/ReorderTasks
    [HttpPost]
    public async Task<IActionResult> ReorderTasks([FromBody] ReorderTasksRequest req)
    {
        if (req.TaskIds is null || req.TaskIds.Count == 0) return BadRequest();
        await taskRepository.ReorderTasksAsync(CurrentUserId, req.TaskIds);
        return Ok();
    }

    // GET /Tasks/SearchMy?q= — AJAX: search Jira issues for the "Add to History" picker
    [HttpGet]
    public async Task<IActionResult> SearchMy(string q)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length < 2) return Ok(Array.Empty<object>());

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null || string.IsNullOrEmpty(user.JiraBaseUrl) || string.IsNullOrEmpty(user.JiraApiToken))
            return Ok(Array.Empty<object>());

        var issues = await jiraService.SearchIssuesAsync(q, user);
        return Ok(issues.Select(i => new { jiraId = i.Key, title = i.Summary, url = i.Url }));
    }

    // POST /Tasks/AddToHistory — AJAX: add a Jira issue to history for a past date
    [HttpPost]
    public async Task<IActionResult> AddToHistory([FromBody] AddToHistoryRequest req)
    {
        if (!DateTime.TryParse(req.Date, out var date) || date.Date >= DateTime.Today)
            return BadRequest(new { error = "Date must be a past date." });

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Unauthorized();

        // Always fetch from Jira to get latest fields (IssueType, version, status, etc.)
        var issue = await jiraService.GetIssueAsync(req.JiraId, user);
        if (issue is null)
            return BadRequest(new { error = $"Issue '{req.JiraId}' not found in Jira." });

        var task = await taskRepository.GetByJiraIdAsync(req.JiraId, CurrentUserId);
        if (task is null)
        {
            task = new TaskItem
            {
                UserId = CurrentUserId,
                JiraId = issue.Key,
                Title = issue.Summary,
                JiraUrl = issue.Url,
                JiraStatus = issue.Status,
                Priority = MapPriority(issue.Priority),
                BranchVersion = issue.FixVersion ?? string.Empty,
                BranchName = issue.BranchName ?? string.Empty,
                DueDate = issue.DueDate,
                IssueType = issue.IssueType,
                IsManualEntry = true
            };
            await taskRepository.CreateAsync(task);
        }
        else
        {
            // Refresh fields that may be missing or stale
            task.Title = issue.Summary;
            task.JiraStatus = issue.Status;
            task.JiraUrl = issue.Url;
            task.IssueType = issue.IssueType;
            task.BranchVersion = issue.FixVersion ?? task.BranchVersion;
            task.BranchName = issue.BranchName ?? task.BranchName;
        }

        task.TaskDate = date.Date;
        task.IsManualEntry = true;
        await taskRepository.UpdateAsync(task);
        return Ok(new { success = true, taskId = task.Id });
    }
}

public sealed record UpdateTaskRowRequest(
    int Id,
    bool IsSelected,
    TaskPriority Priority,
    int TimeHours,
    int TimeMinutes,
    string? Notes);

public sealed record QuickAddRequest(
    string JiraId,
    string Title,
    string JiraUrl,
    string JiraStatus,
    string? Priority,
    string? FixVersion,
    string? BranchName,
    DateTime? DueDate);

public sealed record AddLogModalRequest(
    int TaskItemId,
    string Note,
    string WorkDone,
    int TimeHours,
    int TimeMinutes,
    DateOnly? LogDate);

public sealed record ImportJiraWorklogsRequest(int TaskId, string? Date);

public sealed record SavePrLinksRequest(
    int TaskId,
    IReadOnlyList<JiraTaskTracker.Core.DTOs.JiraPrLinkDto> Links);

public sealed record UpdateLogRequest(
    int Id,
    string Note,
    string WorkDone,
    int TimeHours,
    int TimeMinutes);

public sealed record SummarizePrRequest(int PrLinkId);

public sealed record AddManualPrLinkRequest(int TaskId, string Url);

public sealed record QuickLogRequest(int TaskId, string? Description, int TimeHours, int TimeMinutes);
public sealed record ReorderTasksRequest(List<int> TaskIds);
public sealed record AddToHistoryRequest(string JiraId, string Date);
