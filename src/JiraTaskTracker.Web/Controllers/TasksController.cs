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
    public async Task<IActionResult> Index(int historyPage = 1)
    {
        historyPage = Math.Max(1, historyPage);
        var today = DateTime.Today;

        // Auto-reset selections from previous days so yesterday's tasks
        // appear in history but are not pre-checked for today.
        var stale = await db.Tasks
            .Where(t => t.UserId == CurrentUserId
                     && t.IsSelectedForToday
                     && t.TaskDate != null
                     && t.TaskDate.Value.Date < today)
            .ToListAsync();
        if (stale.Count > 0)
        {
            foreach (var t in stale) t.IsSelectedForToday = false;
            await db.SaveChangesAsync();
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

        // Page N: days [-(page*6)] to [-(page*6 - 5)]  (each page = 6 days)
        var recentTo   = today.AddDays(-(historyPage * 6 - 5));   // e.g. page1 → -1, page2 → -7
        var recentFrom = today.AddDays(-(historyPage * 6));        // e.g. page1 → -6, page2 → -12
        var recentTasks = await taskRepository.GetRecentTasksAsync(CurrentUserId, recentFrom, recentTo);
        var recentGroups = recentTasks
            .GroupBy(t => t.TaskDate!.Value.Date)
            .OrderByDescending(g => g.Key)
            .Select(g => (Date: g.Key, Tasks: (IReadOnlyList<TaskItem>)g.ToList()))
            .ToList();

        var hasOlder = await taskRepository.HasTasksBeforeAsync(CurrentUserId, recentFrom);

        return View(new TaskListViewModel
        {
            Tasks = tasks,
            DisplayDate = today,
            LastSyncedAt = lastSync,
            RecentGroups = recentGroups,
            HistoryPage = historyPage,
            HasOlderHistory = hasOlder
        });
    }

    // POST /Tasks/Refresh
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Refresh()
    {
        var result = await syncService.RefreshStatusesAsync(CurrentUserId);
        TempData[result.Success ? "Success" : "Error"] =
            result.Success ? $"Refreshed status for {result.TasksSynced} tasks." : $"Refresh failed: {result.ErrorMessage}";
        return RedirectToAction(nameof(Index));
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
        if (req.IsSelected && task.SelectedAt is null) task.SelectedAt = DateTime.Now;
        else if (!req.IsSelected) task.SelectedAt = null;
        task.TaskDate = req.IsSelected ? DateTime.Today : null;
        task.Priority = req.Priority;
        task.TimeHours = req.TimeHours;
        task.TimeMinutes = req.TimeMinutes;
        if (req.Notes is not null) task.Notes = req.Notes;

        await taskRepository.UpdateAsync(task);
        return Ok(new { success = true });
    }

    // POST /Tasks/Delete/5
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var task = await taskRepository.GetByIdAsync(id);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        await taskRepository.DeleteAsync(id);
        TempData["Success"] = "Task deleted.";
        return RedirectToAction(nameof(Index));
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
            // Task is visible (assigned or already manual) — truly a duplicate
            if (existing.IsAssignedToMe || existing.IsManualEntry)
                return Conflict(new { error = "This Jira task is already in your list." });

            // Task exists in DB but is hidden (was unassigned from Jira) — re-activate it
            existing.IsManualEntry = true;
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

    // GET /Tasks/GetJiraWorklogs?taskId=5 — AJAX: fetch today's Jira worklogs
    [HttpGet]
    public async Task<IActionResult> GetJiraWorklogs(int taskId)
    {
        var task = await taskRepository.GetByIdAsync(taskId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Unauthorized();

        if (string.IsNullOrEmpty(user.JiraBaseUrl) || string.IsNullOrEmpty(user.JiraApiToken))
            return BadRequest(new { error = "Jira is not configured." });

        var today = DateTime.Today;
        var worklogs = await jiraService.GetWorklogsAsync(task.JiraId, user);
        var todayLogs = worklogs
            .Where(w => w.Started.Date == today &&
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

    // POST /Tasks/ImportJiraWorklogs — AJAX: save today's Jira worklogs to Work Log History (distinct)
    [HttpPost]
    public async Task<IActionResult> ImportJiraWorklogs([FromBody] ImportJiraWorklogsRequest req)
    {
        var task = await taskRepository.GetByIdAsync(req.TaskId);
        if (task is null || task.UserId != CurrentUserId) return NotFound();

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Unauthorized();

        if (string.IsNullOrEmpty(user.JiraBaseUrl) || string.IsNullOrEmpty(user.JiraApiToken))
            return BadRequest(new { error = "Jira is not configured." });

        var today = DateTime.Today;
        var worklogs = await jiraService.GetWorklogsAsync(task.JiraId, user);
        var todayLogs = worklogs
            .Where(w => w.Started.Date == today &&
                        (string.IsNullOrEmpty(user.JiraAccountId) || w.AuthorAccountId == user.JiraAccountId))
            .ToList();

        if (todayLogs.Count == 0) return Ok(new { added = 0 });

        var existingLogs = await db.TaskLogs
            .Where(l => l.TaskItemId == req.TaskId && l.LogDate.Date == today)
            .ToListAsync();

        int added = 0;
        foreach (var wl in todayLogs)
        {
            var hours = wl.TimeSpentSeconds / 3600;
            var minutes = (wl.TimeSpentSeconds % 3600) / 60;
            var note = string.IsNullOrWhiteSpace(wl.Comment)
                ? $"- [Jira] {wl.Author}"
                : string.Join("\n", wl.Comment
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.TrimStart().StartsWith("- ") ? line.TrimStart() : $"- {line.Trim()}"));

            // Distinct: skip if same author-time-comment log already exists today
            var isDuplicate = existingLogs.Any(l =>
                l.TimeHours == hours && l.TimeMinutes == minutes && l.Note == note);

            if (!isDuplicate)
            {
                var log = new JiraTaskTracker.Core.Models.TaskLog
                {
                    TaskItemId = req.TaskId,
                    Note = note,
                    WorkDone = string.Empty,
                    TimeHours = hours,
                    TimeMinutes = minutes,
                    LogDate = today
                };
                await taskLogRepository.CreateAsync(log);
                existingLogs.Add(log);
                added++;
            }
        }

        var totalMinutes = existingLogs.Sum(l => l.TimeHours * 60 + l.TimeMinutes);
        var logH = totalMinutes / 60;
        var logM = totalMinutes % 60;

        return Ok(new { added, logH, logM, date = today.ToString("yyyy-MM-dd") });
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
        return Ok(new { success = true });
    }

    // POST /Tasks/DeleteLog/5 — AJAX: delete a work log entry
    [HttpPost]
    public async Task<IActionResult> DeleteLog(int id)
    {
        var log = await db.TaskLogs
            .Include(l => l.TaskItem)
            .FirstOrDefaultAsync(l => l.Id == id);
        if (log is null || log.TaskItem.UserId != CurrentUserId) return NotFound();

        await taskLogRepository.DeleteAsync(id);
        return Ok(new { success = true });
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

    // POST /Tasks/ReorderTasks
    [HttpPost]
    public async Task<IActionResult> ReorderTasks([FromBody] ReorderTasksRequest req)
    {
        if (req.TaskIds is null || req.TaskIds.Count == 0) return BadRequest();
        await taskRepository.ReorderTasksAsync(CurrentUserId, req.TaskIds);
        return Ok();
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

public sealed record ImportJiraWorklogsRequest(int TaskId);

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
