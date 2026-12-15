SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock = sys.sp_getapplock @Resource=N'SalesManagement.StockMovementHistory.Schema', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=15000;
IF @lock < 0 THROW 51000, N'在庫履歴の準備を開始できませんでした。', 1;
IF OBJECT_ID(N'dbo.T_InventoryActivity', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.T_InventoryActivity (
        Id bigint IDENTITY NOT NULL PRIMARY KEY,
        BatchId uniqueidentifier NOT NULL,
        ProductId int NOT NULL REFERENCES dbo.M_Product(PrID),
        ProductName nvarchar(100) NOT NULL,
        OccurredAt datetimeoffset NOT NULL,
        Kind int NOT NULL CONSTRAINT CK_InventoryActivityKind CHECK (Kind IN (0,1,2,3,4)),
        [Before] int NULL, [After] int NULL,
        Reason nvarchar(240) NOT NULL CONSTRAINT DF_InventoryActivityReason DEFAULT N'',
        ActorId int NOT NULL, ActorOfficeId int NOT NULL, TransactionOfficeId int NOT NULL,
        ActorName nvarchar(100) NOT NULL, ApproverId int NULL,
        OrderId int NULL, ReceiptId int NULL,
        CONSTRAINT UQ_InventoryActivityBatch UNIQUE (BatchId, ProductId),
        CONSTRAINT CK_InventoryActivityMovement CHECK (Kind NOT IN (3,4) OR ([Before] IS NOT NULL AND [After] IS NOT NULL AND [Before] >= 0 AND [After] >= 0 AND [Before] <> [After])),
        CONSTRAINT CK_InventoryActivityApprover CHECK (Kind <> 0 OR (ApproverId IS NOT NULL AND ApproverId <> ActorId)),
        CONSTRAINT CK_InventoryActivityReference CHECK ((Kind=3 AND ReceiptId IS NOT NULL AND OrderId IS NULL) OR (Kind=4 AND OrderId IS NOT NULL AND ReceiptId IS NULL) OR (Kind NOT IN (3,4) AND OrderId IS NULL AND ReceiptId IS NULL))
    );
END
ELSE
BEGIN
    IF COL_LENGTH('dbo.T_InventoryActivity','ApproverId') IS NULL ALTER TABLE dbo.T_InventoryActivity ADD ApproverId int NULL;
    IF COL_LENGTH('dbo.T_InventoryActivity','OrderId') IS NULL ALTER TABLE dbo.T_InventoryActivity ADD OrderId int NULL;
    IF COL_LENGTH('dbo.T_InventoryActivity','ReceiptId') IS NULL ALTER TABLE dbo.T_InventoryActivity ADD ReceiptId int NULL;
    IF COL_LENGTH('dbo.T_InventoryActivity','TransactionOfficeId') IS NULL ALTER TABLE dbo.T_InventoryActivity ADD TransactionOfficeId int NULL;
    IF OBJECT_ID(N'dbo.CK_InventoryActivityAdjustment', N'C') IS NOT NULL ALTER TABLE dbo.T_InventoryActivity DROP CONSTRAINT CK_InventoryActivityAdjustment;
    IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.T_InventoryActivity') AND name=N'ApproverId' AND is_nullable=0)
        ALTER TABLE dbo.T_InventoryActivity ALTER COLUMN ApproverId int NULL;
    IF OBJECT_ID(N'dbo.CK_InventoryActivityKind', N'C') IS NOT NULL ALTER TABLE dbo.T_InventoryActivity DROP CONSTRAINT CK_InventoryActivityKind;
    ALTER TABLE dbo.T_InventoryActivity ADD CONSTRAINT CK_InventoryActivityKind CHECK (Kind IN (0,1,2,3,4));
    IF OBJECT_ID(N'dbo.CK_InventoryActivityMovement', N'C') IS NULL
        ALTER TABLE dbo.T_InventoryActivity ADD CONSTRAINT CK_InventoryActivityMovement CHECK (Kind NOT IN (3,4) OR ([Before] IS NOT NULL AND [After] IS NOT NULL AND [Before] >= 0 AND [After] >= 0 AND [Before] <> [After]));
    IF OBJECT_ID(N'dbo.CK_InventoryActivityApprover', N'C') IS NULL
        ALTER TABLE dbo.T_InventoryActivity ADD CONSTRAINT CK_InventoryActivityApprover CHECK (Kind <> 0 OR (ApproverId IS NOT NULL AND ApproverId <> ActorId));
    IF OBJECT_ID(N'dbo.CK_InventoryActivityReference', N'C') IS NULL
        ALTER TABLE dbo.T_InventoryActivity ADD CONSTRAINT CK_InventoryActivityReference CHECK ((Kind=3 AND ReceiptId IS NOT NULL AND OrderId IS NULL) OR (Kind=4 AND OrderId IS NOT NULL AND ReceiptId IS NULL) OR (Kind NOT IN (3,4) AND OrderId IS NULL AND ReceiptId IS NULL));
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.T_InventoryActivity') AND name=N'UX_InventoryActivity_OrderProduct')
    CREATE UNIQUE INDEX UX_InventoryActivity_OrderProduct ON dbo.T_InventoryActivity(OrderId,ProductId) WHERE OrderId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.T_InventoryActivity') AND name=N'UX_InventoryActivity_ReceiptProduct')
    CREATE UNIQUE INDEX UX_InventoryActivity_ReceiptProduct ON dbo.T_InventoryActivity(ReceiptId,ProductId) WHERE ReceiptId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.T_InventoryActivity') AND name=N'IX_InventoryActivity_ProductKindDate')
    CREATE INDEX IX_InventoryActivity_ProductKindDate ON dbo.T_InventoryActivity(ProductId,Kind,OccurredAt DESC,Id DESC);
COMMIT TRANSACTION;
