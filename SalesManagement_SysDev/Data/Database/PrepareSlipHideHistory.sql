BEGIN TRANSACTION;
BEGIN TRY
    DECLARE @lockResult int;
    EXEC @lockResult = sys.sp_getapplock @Resource=N'SalesManagement.SlipHideHistory.Schema',
        @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000;
    IF @lockResult < 0 THROW 51000, 'Could not initialize slip hide history.', 1;
    IF OBJECT_ID(N'dbo.T_ArrivalHideHistory', N'U') IS NULL
        CREATE TABLE dbo.T_ArrivalHideHistory
        (Id bigint IDENTITY(1,1) PRIMARY KEY, ArID int NOT NULL, EmID int NOT NULL,
         Reason nvarchar(500) NOT NULL, RecordedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
    IF OBJECT_ID(N'dbo.T_ShipmentHideHistory', N'U') IS NULL
        CREATE TABLE dbo.T_ShipmentHideHistory
        (Id bigint IDENTITY(1,1) PRIMARY KEY, ShID int NOT NULL, EmID int NOT NULL,
         Reason nvarchar(500) NOT NULL, RecordedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
