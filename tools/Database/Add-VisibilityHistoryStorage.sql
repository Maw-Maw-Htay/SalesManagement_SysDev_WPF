SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.T_VisibilityHistory', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.T_VisibilityHistory
    (
        Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_T_VisibilityHistory PRIMARY KEY,
        Module nvarchar(20) NOT NULL,
        TargetId int NOT NULL,
        TargetCode nvarchar(40) NOT NULL,
        TargetName nvarchar(200) NOT NULL,
        Operation nvarchar(12) NOT NULL,
        RecordedAt datetimeoffset NOT NULL,
        ActorId int NOT NULL,
        ActorName nvarchar(100) NOT NULL,
        ActorOfficeName nvarchar(100) NOT NULL,
        ScopeOfficeId int NULL,
        Reason nvarchar(max) NOT NULL,
        Comment nvarchar(200) NOT NULL
    );
    CREATE INDEX IX_T_VisibilityHistory_Module_TargetId_Id ON dbo.T_VisibilityHistory (Module, TargetId, Id);
    CREATE INDEX IX_T_VisibilityHistory_ScopeOfficeId_RecordedAt ON dbo.T_VisibilityHistory (ScopeOfficeId, RecordedAt);
END;

COMMIT TRANSACTION;
