# Jira Task Tracker

A responsive ASP.NET Core MVC web application for tracking Jira tasks with hourly background sync, inline editing, manual task entry, and per-task work logs.

## Tech Stack

| Layer | Technology |
|---|---|
| Backend | ASP.NET Core MVC (.NET 10) |
| Database | SQL Server (EF Core 10) |
| Frontend | Bootstrap 5.3, Bootstrap Icons |
| Auth | Cookie-based authentication |
| Background | IHostedService (hourly Jira sync) |

---

## Project Structure

```
src/
├── JiraTaskTracker.Core/           # Domain models, interfaces, DTOs
│   ├── Models/                     # User, Project, TaskItem, TaskLog, etc.
│   ├── Interfaces/                 # Repository & service contracts
│   └── DTOs/                       # Jira API response DTOs
├── JiraTaskTracker.Infrastructure/ # Data access & external services
│   ├── Data/                       # AppDbContext + EF migrations
│   ├── Repositories/               # EF Core repository implementations
│   ├── Services/                   # JiraService, SyncService
│   ├── BackgroundJobs/             # JiraSyncBackgroundService (hourly)
│   └── Extensions/                 # ServiceCollectionExtensions
└── JiraTaskTracker.Web/            # ASP.NET Core MVC app
    ├── Controllers/                # Account, Tasks, Settings
    ├── Views/                      # Razor views
    ├── Models/ViewModels/          # View-specific models
    └── wwwroot/                    # Static assets (CSS, JS)
scripts/
└── database.sql                    # Idempotent SQL script (EF-generated)
```

---

## Setup Instructions

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- SQL Server (local or remote) — LocalDB also works
- A Jira account with API token access

### 1. Database Setup

**Option A – Auto-migrate on startup (default)**

The app runs `db.Database.Migrate()` on startup. Just configure your connection string.

**Option B – Run SQL script manually**

```sql
-- Run against your SQL Server instance:
scripts/database.sql
```

### 2. Configure Connection String

Edit `src/JiraTaskTracker.Web/appsettings.json`:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=JiraTaskTracker;Trusted_Connection=True;TrustServerCertificate=True;"
  }
}
```

For SQL Server with username/password:
```
Server=localhost;Database=JiraTaskTracker;User Id=sa;Password=YourPassword;TrustServerCertificate=True;
```

### 3. Run the Application

```bash
cd src/JiraTaskTracker.Web
dotnet run
```

Navigate to `https://localhost:5001` (or the port shown in console).

### 4. First-Time Setup

1. **Register** an account at `/Account/Register`
2. **Log in** and go to **Jira Settings** (`/Settings/Jira`)
3. Enter:
   - **Jira Base URL**: `https://yourorg.atlassian.net`
   - **Jira Account ID**: found in your Atlassian profile URL
   - **API Token**: generate at [id.atlassian.com → Security → API tokens](https://id.atlassian.com/manage-profile/security/api-tokens)
4. Click **Test Connection** to verify
5. Click **Refresh** on the dashboard to pull today's tasks

---

## Features

### Dashboard (`/Tasks`)
- Displays today's Jira tasks in a responsive sticky-header table
- Inline editing: checkbox, priority, time (hours/minutes), notes — auto-saved via AJAX
- One-click **Copy** for git branch names
- **Refresh** button for manual Jira sync
- Row color-coded by status:
  - Gray → Pending
  - Purple → In Progress
  - Yellow → Need More Info
  - Green → Done
  - Red → Test Failed / Reopen

### Task Detail (`/Tasks/Details/{id}`)
- Full task info card
- **Work Log** form — add daily notes, work done, time
- Log history sorted by date
- **AI Summary** panel — placeholder for Copilot/AI commit analysis

### Manual Task Entry (`/Tasks/Create`)
- Add any Jira ticket by ID, title, priority, branch info

### Background Sync
- Automatically pulls today's assigned Jira issues every **1 hour**
- Only updates today's tasks; historical data is preserved
- Sync logs recorded in `SyncLogs` table

### Jira Settings (`/Settings/Jira`)
- Per-user Jira credentials (Base URL, Account ID, API Token)
- **Test Connection** button

---

## Database Tables

| Table | Purpose |
|---|---|
| `Users` | App accounts with Jira credentials |
| `Projects` | Jira projects per user |
| `Tasks` | Jira issues + user annotations |
| `TaskLogs` | Daily work log entries per task |
| `TaskDetails` | AI summaries and extended data |
| `SyncLogs` | Audit log of each sync operation |

---

## Development

### Add a new EF Core migration

```bash
dotnet ef migrations add <MigrationName> \
  --project src/JiraTaskTracker.Infrastructure \
  --startup-project src/JiraTaskTracker.Web \
  --output-dir Data/Migrations
```

### Regenerate SQL script

```bash
dotnet ef migrations script \
  --project src/JiraTaskTracker.Infrastructure \
  --startup-project src/JiraTaskTracker.Web \
  --output scripts/database.sql \
  --idempotent
```

---

## Security Notes

- Passwords are hashed with SHA-256 + salt (upgrade to BCrypt for production)
- Jira API tokens are stored in the database — use encryption at rest in production
- CSRF protection via ASP.NET Core anti-forgery tokens on all POST requests
- All task routes require authentication (`[Authorize]`)
