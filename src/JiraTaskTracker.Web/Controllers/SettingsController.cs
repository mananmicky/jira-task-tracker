using System.Security.Claims;
using JiraTaskTracker.Core.Interfaces;
using JiraTaskTracker.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JiraTaskTracker.Web.Controllers;

[Authorize]
public sealed class SettingsController(IUserRepository userRepository, IJiraService jiraService) : Controller
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<IActionResult> Jira()
    {
        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return RedirectToAction("Logout", "Account");

        return View(new JiraSettingsViewModel
        {
            JiraBaseUrl = user.JiraBaseUrl,
            JiraApiToken = user.JiraApiToken,
            JiraAccountId = user.JiraAccountId
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Jira(JiraSettingsViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return NotFound();

        user.JiraBaseUrl = model.JiraBaseUrl.TrimEnd('/');
        user.JiraApiToken = model.JiraApiToken;
        user.JiraAccountId = model.JiraAccountId;

        await userRepository.UpdateAsync(user);
        TempData["Success"] = "Jira settings saved.";
        return RedirectToAction(nameof(Jira));
    }

    [HttpPost]
    public async Task<IActionResult> TestJiraConnection()
    {
        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Json(new { success = false, message = "User not found" });

        var ok = await jiraService.TestConnectionAsync(user);
        return Json(new { success = ok, message = ok ? "Connection successful!" : "Connection failed. Check your credentials." });
    }

    [HttpPost]
    public async Task<IActionResult> FetchJiraAccountId()
    {
        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return Json(new { success = false, message = "User not found" });

        if (string.IsNullOrEmpty(user.JiraBaseUrl) || string.IsNullOrEmpty(user.JiraApiToken))
            return Json(new { success = false, message = "Please save your Jira Base URL and API Token first." });

        var result = await jiraService.GetCurrentUserAsync(user);
        if (result is null)
            return Json(new { success = false, message = "Could not fetch account info. Check your credentials." });

        // Auto-save the account ID
        user.JiraAccountId = result.Value.AccountId;
        await userRepository.UpdateAsync(user);

        return Json(new
        {
            success = true,
            accountId = result.Value.AccountId,
            displayName = result.Value.DisplayName,
            email = result.Value.Email
        });
    }

    [HttpGet]
    public async Task<IActionResult> GitHub()
    {
        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return RedirectToAction("Logout", "Account");

        return View(new GitHubSettingsViewModel { GitHubToken = user.GitHubToken });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> GitHub(GitHubSettingsViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await userRepository.GetByIdAsync(CurrentUserId);
        if (user is null) return NotFound();

        user.GitHubToken = model.GitHubToken.Trim();
        await userRepository.UpdateAsync(user);
        TempData["Success"] = "GitHub settings saved.";
        return RedirectToAction(nameof(GitHub));
    }
}
