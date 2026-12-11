SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.M_Product', N'U') IS NULL OR OBJECT_ID(N'dbo.T_Stock', N'U') IS NULL
    THROW 51000, N'対象のデータベースに商品または在庫テーブルがありません。', 1;

IF OBJECT_ID(N'dbo.T_InventoryActivity', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.T_InventoryActivity (
        Id bigint IDENTITY NOT NULL CONSTRAINT PK_T_InventoryActivity PRIMARY KEY,
        BatchId uniqueidentifier NOT NULL,
        ProductId int NOT NULL REFERENCES dbo.M_Product (PrID),
        ProductName nvarchar(100) NOT NULL,
        OccurredAt datetimeoffset NOT NULL,
        Kind int NOT NULL CONSTRAINT CK_InventoryActivityKind CHECK (Kind = 0),
        [Before] int NOT NULL,
        [After] int NOT NULL,
        Reason nvarchar(200) NOT NULL,
        ActorId int NOT NULL,
        ActorOfficeId int NOT NULL,
        ActorName nvarchar(100) NOT NULL,
        ApproverId int NOT NULL,
        CONSTRAINT UQ_InventoryActivityBatch UNIQUE (BatchId, ProductId),
        CONSTRAINT CK_InventoryActivityAdjustment CHECK (
            [Before] >= 0 AND [After] >= 0 AND [Before] <> [After] AND ApproverId <> ActorId)
    );
    CREATE INDEX IX_InventoryActivity_ProductKindDate
        ON dbo.T_InventoryActivity (ProductId, Kind, OccurredAt DESC, Id DESC);
END;

COMMIT TRANSACTION;
