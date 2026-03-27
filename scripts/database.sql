IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE TABLE [Users] (
        [Id] int NOT NULL IDENTITY,
        [Username] nvarchar(100) NOT NULL,
        [Email] nvarchar(200) NOT NULL,
        [PasswordHash] nvarchar(max) NOT NULL,
        [JiraBaseUrl] nvarchar(500) NOT NULL,
        [JiraApiToken] nvarchar(500) NOT NULL,
        [JiraAccountId] nvarchar(200) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [LastLoginAt] datetime2 NULL,
        CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE TABLE [Projects] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [JiraProjectKey] nvarchar(50) NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_Projects] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Projects_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE TABLE [SyncLogs] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [SyncedAt] datetime2 NOT NULL,
        [IsSuccess] bit NOT NULL,
        [ErrorMessage] nvarchar(1000) NOT NULL,
        [TasksSynced] int NOT NULL,
        [Trigger] int NOT NULL,
        CONSTRAINT [PK_SyncLogs] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SyncLogs_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE TABLE [Tasks] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [ProjectId] int NULL,
        [JiraId] nvarchar(50) NOT NULL,
        [Title] nvarchar(500) NOT NULL,
        [JiraStatus] nvarchar(100) NOT NULL,
        [Priority] int NOT NULL,
        [BranchVersion] nvarchar(200) NOT NULL,
        [BranchName] nvarchar(300) NOT NULL,
        [JiraUrl] nvarchar(500) NOT NULL,
        [IsManualEntry] bit NOT NULL,
        [IsSelectedForToday] bit NOT NULL,
        [SelectedDate] datetime2 NULL,
        [TimeHours] int NOT NULL,
        [TimeMinutes] int NOT NULL,
        [Notes] nvarchar(2000) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        [DueDate] datetime2 NULL,
        CONSTRAINT [PK_Tasks] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Tasks_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Tasks_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE TABLE [TaskDetails] (
        [Id] int NOT NULL IDENTITY,
        [TaskItemId] int NOT NULL,
        [AiSummary] nvarchar(max) NOT NULL,
        [CommitMessages] nvarchar(max) NOT NULL,
        [SummaryGeneratedAt] datetime2 NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_TaskDetails] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TaskDetails_Tasks_TaskItemId] FOREIGN KEY ([TaskItemId]) REFERENCES [Tasks] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE TABLE [TaskLogs] (
        [Id] int NOT NULL IDENTITY,
        [TaskItemId] int NOT NULL,
        [Note] nvarchar(2000) NOT NULL,
        [WorkDone] nvarchar(2000) NOT NULL,
        [TimeHours] int NOT NULL,
        [TimeMinutes] int NOT NULL,
        [LogDate] datetime2 NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_TaskLogs] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TaskLogs_Tasks_TaskItemId] FOREIGN KEY ([TaskItemId]) REFERENCES [Tasks] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Projects_UserId] ON [Projects] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_SyncLogs_UserId] ON [SyncLogs] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TaskDetails_TaskItemId] ON [TaskDetails] ([TaskItemId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TaskLogs_TaskItemId] ON [TaskLogs] ([TaskItemId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Tasks_JiraId_UserId] ON [Tasks] ([JiraId], [UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Tasks_ProjectId] ON [Tasks] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Tasks_UserId] ON [Tasks] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Users_Email] ON [Users] ([Email]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Users_Username] ON [Users] ([Username]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260318130140_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260318130140_InitialCreate', N'10.0.5');
END;

COMMIT;
GO

