SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock = sys.sp_getapplock @Resource = N'SalesManagement.InventorySettings.Schema',
    @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lock < 0 THROW 51000, N'発注方式設定の準備を開始できませんでした。', 1;
IF OBJECT_ID(N'dbo.M_Product', N'U') IS NULL
    THROW 51000, N'商品テーブルがあるデータベースを選択してください。', 1;
IF OBJECT_ID(N'dbo.T_InventorySetting', N'U') IS NULL
    CREATE TABLE dbo.T_InventorySetting (
        ProductId int NOT NULL PRIMARY KEY REFERENCES dbo.M_Product (PrID),
        Mode int NULL,
        ReorderPoint int NULL,
        OrderQuantity int NULL,
        IntervalDays int NULL,
        TargetQuantity int NULL,
        NextOrderDate date NULL,
        Version rowversion NOT NULL
    );
COMMIT TRANSACTION;
