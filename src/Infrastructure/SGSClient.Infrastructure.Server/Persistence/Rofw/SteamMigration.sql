-- SQL Server. Run once in maintenance mode against the intended database after backup.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
BEGIN TRAN;
IF COL_LENGTH('dbo.Players','PasswordHash') IS NULL
    ALTER TABLE dbo.Players ADD PasswordHash nvarchar(512) NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Players') AND name='UX_GamePlayerName')
    CREATE UNIQUE INDEX UX_GamePlayerName ON dbo.Players(Name);
IF OBJECT_ID('dbo.GameSessions','U') IS NULL
BEGIN
    CREATE TABLE dbo.GameSessions(
        TokenHash binary(32) PRIMARY KEY,
        PlayerId int NOT NULL REFERENCES dbo.Players(Id),
        ExpiresUtc datetime2 NOT NULL
    );
    CREATE INDEX IX_GameSessionsExpiry ON dbo.GameSessions(ExpiresUtc);
END;
IF OBJECT_ID('dbo.RankedRuns','U') IS NULL
BEGIN
    CREATE TABLE dbo.RankedRuns(
        RunId uniqueidentifier PRIMARY KEY,
        PlayerId int NOT NULL REFERENCES dbo.Players(Id),
        Started datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
        Fractions int NOT NULL CHECK (Fractions BETWEEN 1 AND 5),
        Submitted datetime2 NULL,
        Wins int NULL,
        Rounds int NULL,
        Risk bit NULL,
        Abandoned bit NULL,
        Reviewed datetime2 NULL,
        LpBefore int NULL,
        LpAfter int NULL
    );
    CREATE UNIQUE INDEX UX_ActiveRun ON dbo.RankedRuns(PlayerId) WHERE Submitted IS NULL;
    CREATE INDEX IX_RankedReview ON dbo.RankedRuns(Submitted) WHERE Reviewed IS NULL;
END;
COMMIT;
