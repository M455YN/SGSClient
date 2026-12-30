-- Apply to the ROFW database before deploying this version. All legacy rows keep a NULL seed.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF COL_LENGTH('dbo.RankedRuns','FractionMask') IS NULL
    ALTER TABLE dbo.RankedRuns ADD FractionMask varchar(5) NULL;
IF COL_LENGTH('dbo.RankedRuns','ShopSeed') IS NULL
    ALTER TABLE dbo.RankedRuns ADD ShopSeed int NULL, RoundLog varchar(max) NULL,
        ReviewReason varchar(32) NULL;
COMMIT;
GO
-- Same-owner chaining: grant EXECUTE on this procedure to the runtime role.
-- It does not need UPDATE on Players.LP, Reviewed, LpBefore or LpAfter.
CREATE OR ALTER PROCEDURE dbo.RofwSettleRun
    @run uniqueidentifier, @player int, @before int, @after int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @@TRANCOUNT = 0 THROW 51002,'Settlement requires a transaction',1;
    UPDATE dbo.RankedRuns SET LpBefore=@before,LpAfter=@after,Reviewed=SYSUTCDATETIME()
    WHERE RunId=@run AND PlayerId=@player AND Reviewed IS NULL AND Submitted IS NOT NULL
        AND ShopSeed IS NOT NULL AND RoundLog IS NOT NULL AND ReviewReason IS NULL;
    IF @@ROWCOUNT<>1 THROW 51001,'Run unavailable',1;
    UPDATE dbo.Players SET LP=@after WHERE Id=@player AND LP=@before;
    IF @@ROWCOUNT<>1 THROW 51000,'LP changed',1;
END;
GO
