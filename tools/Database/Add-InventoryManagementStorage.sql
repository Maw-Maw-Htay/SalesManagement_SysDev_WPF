-- Apply only to a database approved for the inventory management upgrade.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @lock int;
EXEC @lock = sys.sp_getapplock @Resource = N'SalesManagement.InventoryManagement.Schema',
    @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lock < 0 THROW 51000, N'在庫管理の更新を開始できませんでした。', 1;

IF OBJECT_ID(N'dbo.M_Product', N'U') IS NULL OR OBJECT_ID(N'dbo.T_Stock', N'U') IS NULL
    THROW 51000, N'対象のデータベースに商品または在庫テーブルがありません。', 1;

IF OBJECT_ID(N'dbo.T_InventorySetting', N'U') IS NULL
    CREATE TABLE dbo.T_InventorySetting (
        ProductId int NOT NULL PRIMARY KEY REFERENCES dbo.M_Product (PrID),
        VisibilityFlag int NOT NULL CONSTRAINT DF_InventoryVisibility DEFAULT 0
            CONSTRAINT CK_InventoryVisibility CHECK (VisibilityFlag IN (0, 2)),
        Mode int NULL,
        ReorderPoint int NULL,
        OrderQuantity int NULL,
        IntervalDays int NULL,
        TargetQuantity int NULL,
        NextOrderDate date NULL,
        Version rowversion NOT NULL
    );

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
        ApproverId int NULL,
        CONSTRAINT UQ_InventoryActivityBatch UNIQUE (BatchId, ProductId),
        CONSTRAINT CK_InventoryActivityAdjustment CHECK (Kind <> 0 OR (
            [Before] IS NOT NULL AND [Before] >= 0 AND [After] IS NOT NULL AND [After] >= 0
            AND [Before] <> [After] AND ApproverId IS NOT NULL AND ApproverId <> ActorId)),
        CONSTRAINT CK_InventoryActivityMovement CHECK (Kind NOT IN (3, 4) OR (
            [Before] IS NOT NULL AND [After] IS NOT NULL AND [Before] >= 0 AND [After] >= 0 AND [Before] <> [After]))
    );
    CREATE INDEX IX_InventoryActivity_ProductKindDate
        ON dbo.T_InventoryActivity (ProductId, Kind, OccurredAt DESC, Id DESC);
END;

COMMIT TRANSACTION;
