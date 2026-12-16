-- Run in the application's existing database as its owner before confirming purchase orders.
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @lockResult int;
    EXEC @lockResult = sys.sp_getapplock @Resource = N'SalesManagement.PurchaseSchema.Setup',
        @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
    IF @lockResult < 0 THROW 51000, N'発注の営業所列を準備できませんでした。', 1;

    IF OBJECT_ID(N'dbo.T_Hattyu', N'U') IS NULL
        THROW 51000, N'発注テーブルがあるデータベースを選択してください。', 1;

    IF COL_LENGTH(N'dbo.T_Hattyu', N'RegisteredOfficeId') IS NULL
        ALTER TABLE dbo.T_Hattyu ADD RegisteredOfficeId int NULL;
    COMMIT TRANSACTION;

    -- Commit the login requirement before changing columns used only by purchase confirmation.
    BEGIN TRANSACTION;
    EXEC @lockResult = sys.sp_getapplock @Resource = N'SalesManagement.PurchaseSchema.Setup',
        @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
    IF @lockResult < 0 THROW 51000, N'入庫の担当社員IDと入庫日列を準備できませんでした。', 1;

    IF COL_LENGTH(N'dbo.T_Warehousing', N'WaDate') IS NULL OR COL_LENGTH(N'dbo.T_Warehousing', N'EmID') IS NULL
        THROW 51000, N'入庫テーブルに入庫日列または担当社員ID列がありません。', 1;

    IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.T_Warehousing')
        AND name = N'WaDate' AND is_nullable = 0)
        ALTER TABLE dbo.T_Warehousing ALTER COLUMN WaDate date NULL;
    IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.T_Warehousing')
        AND name = N'EmID' AND is_nullable = 0)
    BEGIN
        -- Preserve the employee foreign key on the legacy schema during the column change.
        DECLARE @legacyEmployeeFk int = OBJECT_ID(N'dbo.FK_T_Warehousing_ToM_Employee', N'F');
        DECLARE @hasStandardEmployeeFk bit = CASE WHEN EXISTS (
            SELECT 1 FROM sys.foreign_keys AS fk
            JOIN sys.foreign_key_columns AS col ON col.constraint_object_id = fk.object_id
            WHERE fk.object_id = @legacyEmployeeFk
                AND fk.parent_object_id = OBJECT_ID(N'dbo.T_Warehousing')
                AND fk.referenced_object_id = OBJECT_ID(N'dbo.M_Employee')
                AND COL_NAME(col.parent_object_id, col.parent_column_id) = N'EmID'
                AND COL_NAME(col.referenced_object_id, col.referenced_column_id) = N'EmID'
                AND fk.delete_referential_action = 1 AND fk.update_referential_action = 0
                AND fk.is_disabled = 0 AND fk.is_not_trusted = 0 AND fk.is_not_for_replication = 0
                AND (SELECT COUNT(*) FROM sys.foreign_key_columns
                    WHERE constraint_object_id = fk.object_id) = 1
        ) THEN 1 ELSE 0 END;
        IF @hasStandardEmployeeFk = 1
            ALTER TABLE dbo.T_Warehousing DROP CONSTRAINT FK_T_Warehousing_ToM_Employee;

        ALTER TABLE dbo.T_Warehousing ALTER COLUMN EmID int NULL;

        IF @hasStandardEmployeeFk = 1
            ALTER TABLE dbo.T_Warehousing WITH CHECK ADD CONSTRAINT FK_T_Warehousing_ToM_Employee
                FOREIGN KEY (EmID) REFERENCES dbo.M_Employee (EmID) ON DELETE CASCADE;
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
