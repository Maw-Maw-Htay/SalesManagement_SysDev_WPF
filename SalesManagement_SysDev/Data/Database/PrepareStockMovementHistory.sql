SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @lock int;
EXEC @lock = sys.sp_getapplock @Resource = N'SalesManagement.StockMovementHistory.Schema',
    @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lock < 0 THROW 51000, N'在庫移動履歴の準備を開始できませんでした。', 1;

IF OBJECT_ID(N'dbo.M_Product', N'U') IS NULL OR OBJECT_ID(N'dbo.T_Stock', N'U') IS NULL
    THROW 51000, N'対象データベースに商品または在庫テーブルがありません。', 1;

IF OBJECT_ID(N'dbo.T_InventoryActivity', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.T_InventoryActivity (
        Id bigint IDENTITY NOT NULL PRIMARY KEY,
        BatchId uniqueidentifier NOT NULL,
        ProductId int NOT NULL REFERENCES dbo.M_Product (PrID),
        ProductName nvarchar(100) NOT NULL,
        OccurredAt datetimeoffset NOT NULL,
        Kind int NOT NULL CONSTRAINT CK_InventoryActivityKind CHECK (Kind IN (0, 1, 2, 3, 4)),
        [Before] int NULL,
        [After] int NULL,
        Reason nvarchar(240) NOT NULL,
        ActorId int NOT NULL,
        ActorOfficeId int NOT NULL,
        ActorName nvarchar(100) NOT NULL,
        CONSTRAINT UQ_InventoryActivityBatch UNIQUE (BatchId, ProductId),
        CONSTRAINT CK_InventoryActivityMovement CHECK (Kind NOT IN (3, 4) OR (
            [Before] IS NOT NULL AND [After] IS NOT NULL AND [Before] >= 0 AND [After] >= 0 AND [Before] <> [After]))
    );
    CREATE INDEX IX_InventoryActivity_ProductKindDate
        ON dbo.T_InventoryActivity (ProductId, Kind, OccurredAt DESC, Id DESC);
END;
ELSE IF OBJECT_ID(N'dbo.CK_InventoryActivityMovement', N'C') IS NULL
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
