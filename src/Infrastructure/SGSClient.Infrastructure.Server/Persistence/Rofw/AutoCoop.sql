-- Run once on the Rofw database before deploying the API.
IF OBJECT_ID(N'dbo.AutoCoop', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AutoCoop (
        Id int IDENTITY PRIMARY KEY,
        Version nvarchar(128) NOT NULL,
        Name nvarchar(256) NOT NULL,
        FaceId int NOT NULL,
        Date datetime2 NOT NULL,
        LP int NOT NULL,
        PlayerId int NOT NULL,
        PartnerId int NOT NULL,
        Comp nvarchar(max) NOT NULL,
        Round int NOT NULL
    );
    CREATE INDEX IX_AutoCoop_Round ON dbo.AutoCoop(Round, PlayerId, PartnerId);
END;

IF COL_LENGTH('dbo.AutoCoop', 'ThirdPlayerId') IS NULL
    ALTER TABLE dbo.AutoCoop ADD ThirdPlayerId int NULL;
