-- Run against the intended SalesManagement database after installing inventory management storage.
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.T_InventoryActivity', N'U') IS NULL
    THROW 50001, N'在庫管理用のデータベース更新を先に適用してください。', 1;

BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.CK_InventoryActivityMovement', N'C') IS NULL
BEGIN
    IF OBJECT_ID(N'dbo.CK_InventoryActivityKind', N'C') IS NOT NULL
        ALTER TABLE dbo.T_InventoryActivity DROP CONSTRAINT CK_InventoryActivityKind;

    ALTER TABLE dbo.T_InventoryActivity WITH CHECK ADD CONSTRAINT CK_InventoryActivityKind
        CHECK (Kind IN (0, 1, 2, 3, 4));
    ALTER TABLE dbo.T_InventoryActivity WITH CHECK ADD CONSTRAINT CK_InventoryActivityMovement
        CHECK (Kind NOT IN (3, 4) OR (
            [Before] IS NOT NULL AND [After] IS NOT NULL AND [Before] >= 0 AND [After] >= 0 AND [Before] <> [After]));
END;

COMMIT TRANSACTION;
