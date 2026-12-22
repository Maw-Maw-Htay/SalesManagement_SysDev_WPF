-- Apply only to the catalog explicitly selected by the database owner.
-- The test harness must set OperationHistoryExpectedCatalog to the generated catalog
-- name on this same connection before submitting this single batch.
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;

DECLARE @expectedCatalog sysname =
    TRY_CONVERT(sysname, SESSION_CONTEXT(N'OperationHistoryExpectedCatalog'));

IF @expectedCatalog IS NULL
    OR DB_NAME() <> @expectedCatalog
    OR (DB_NAME() NOT LIKE N'SalesManagement[_]OperationHistoryChecks[_]%' AND ISNULL(TRY_CONVERT(int, SESSION_CONTEXT(N'OperationHistoryOwnerApproved')), 0) <> 1)
    THROW 51000, N'Select and authorize the target catalog on this connection before running this script.', 1;

IF @@TRANCOUNT <> 0
    THROW 51001, N'Run the schema migration outside an existing transaction.', 1;

SET XACT_ABORT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @lockResult int;
    EXEC @lockResult = sys.sp_getapplock
        @Resource = N'SalesManagement.OperationHistory.Schema',
        @LockMode = 'Exclusive',
        @LockOwner = 'Transaction',
        @LockTimeout = 15000;

    IF @lockResult < 0
        THROW 51002, N'Could not acquire the operation history schema lock.', 1;

    IF OBJECT_ID(N'dbo.T_OperationHistory', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.T_OperationHistory
        (
            Id bigint IDENTITY(1,1) NOT NULL,
            CommandId uniqueidentifier NOT NULL,
            IsCommandRoot bit NOT NULL,
            RecordedAt datetimeoffset(7) NOT NULL
                CONSTRAINT DF_OperationHistory_RecordedAt DEFAULT TODATETIMEOFFSET(SYSUTCDATETIME(), 0),
            ModuleCode varchar(24) NOT NULL,
            TargetType varchar(24) NOT NULL,
            TargetKey varchar(64) NOT NULL,
            TargetNumber nvarchar(64) NOT NULL,
            TargetName nvarchar(200) NULL,
            OperationCode varchar(32) NOT NULL,
            ActorEmployeeId int NOT NULL,
            ActorName nvarchar(100) NOT NULL,
            ActorOfficeId int NOT NULL,
            ActorOfficeName nvarchar(100) NOT NULL,
            ScopeOfficeId int NULL,
            ApproverEmployeeId int NULL,
            ApprovedAt datetimeoffset(7) NULL,
            Reason nvarchar(max) NULL,
            PayloadVersion smallint NOT NULL CONSTRAINT DF_OperationHistory_PayloadVersion DEFAULT (1),
            BeforeJson nvarchar(max) NULL,
            AfterJson nvarchar(max) NULL,
            LegacySource varchar(24) NULL,
            LegacyEventId bigint NULL,
            CONSTRAINT PK_OperationHistory PRIMARY KEY CLUSTERED (Id),
            CONSTRAINT CK_OperationHistory_Module CHECK (ModuleCode IN
                ('orders', 'chumon', 'purchasing', 'warehousing', 'outbound',
                 'arrival', 'shipping', 'sales', 'inventory', 'customer', 'product', 'employee')),
            CONSTRAINT CK_OperationHistory_Operation CHECK (OperationCode IN
                ('register', 'import', 'generate', 'update', 'confirm', 'hide', 'restore',
                 'assign_office', 'adjust_stock', 'update_reorder', 'change_assignment',
                 'change_password', 'save_draft', 'delete_draft')),
            CONSTRAINT CK_OperationHistory_Ids CHECK
                (LEN(TargetKey) > 0 AND ActorEmployeeId > 0 AND ActorOfficeId > 0
                 AND (ScopeOfficeId IS NULL OR ScopeOfficeId > 0)),
            CONSTRAINT CK_OperationHistory_Payload CHECK
                (PayloadVersion > 0 AND (BeforeJson IS NULL OR ISJSON(BeforeJson) = 1)
                 AND (AfterJson IS NULL OR ISJSON(AfterJson) = 1)),
            CONSTRAINT CK_OperationHistory_Legacy CHECK
                ((LegacySource IS NULL AND LegacyEventId IS NULL) OR
                 (LegacySource IS NOT NULL AND LegacyEventId IS NOT NULL AND LegacyEventId > 0
                  AND ((LegacySource = 'order' AND ModuleCode = 'orders')
                    OR (LegacySource = 'employee_assignment' AND ModuleCode = 'employee')))),
            CONSTRAINT CK_OperationHistory_Approval CHECK
                ((ApproverEmployeeId IS NULL AND ApprovedAt IS NULL) OR
                 (ApproverEmployeeId IS NOT NULL AND ApprovedAt IS NOT NULL
                  AND ApproverEmployeeId > 0 AND ApproverEmployeeId <> ActorEmployeeId))
        );

        CREATE UNIQUE INDEX UX_OperationHistory_CommandEvent
            ON dbo.T_OperationHistory (CommandId, ModuleCode, TargetType, TargetKey, OperationCode);
        CREATE UNIQUE INDEX UX_OperationHistory_CommandRoot
            ON dbo.T_OperationHistory (CommandId) WHERE IsCommandRoot = 1;
        CREATE UNIQUE INDEX UX_OperationHistory_LegacyEvent
            ON dbo.T_OperationHistory (LegacySource, LegacyEventId)
            WHERE LegacySource IS NOT NULL AND LegacyEventId IS NOT NULL;
        CREATE INDEX IX_OperationHistory_RecordedAt
            ON dbo.T_OperationHistory (RecordedAt DESC, Id DESC);
        CREATE INDEX IX_OperationHistory_ModuleOfficeTime
            ON dbo.T_OperationHistory (ModuleCode, ScopeOfficeId, RecordedAt DESC, Id DESC);
        CREATE INDEX IX_OperationHistory_TargetTime
            ON dbo.T_OperationHistory (ModuleCode, TargetType, TargetKey, RecordedAt DESC, Id DESC);

        EXEC sys.sp_addextendedproperty
            @name = N'OperationHistorySchemaVersion', @value = 1,
            @level0type = N'SCHEMA', @level0name = N'dbo',
            @level1type = N'TABLE', @level1name = N'T_OperationHistory';
    END;

    IF NOT EXISTS
    (
        SELECT 1 FROM sys.extended_properties
        WHERE class = 1 AND major_id = OBJECT_ID(N'dbo.T_OperationHistory', N'U')
          AND minor_id = 0 AND name = N'OperationHistorySchemaVersion'
          AND TRY_CONVERT(int, value) = 1
    )
        THROW 51003, N'Unexpected operation history schema version. Review before continuing.', 1;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
