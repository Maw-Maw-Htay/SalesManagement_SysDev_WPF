SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock = sys.sp_getapplock @Resource=N'SalesManagement.StockMovementHistory.Schema', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=15000;
IF @lock < 0 THROW 51000, N'在庫履歴の準備を開始できませんでした。', 1;
IF OBJECT_ID(N'dbo.M_Product', N'U') IS NULL OR OBJECT_ID(N'dbo.T_Stock', N'U') IS NULL
    THROW 51000, N'商品または在庫テーブルがありません。', 1;

IF OBJECT_ID(N'dbo.T_InventoryActivity', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.T_InventoryActivity (
        Id bigint IDENTITY NOT NULL PRIMARY KEY,
        BatchId uniqueidentifier NOT NULL,
        ProductId int NOT NULL REFERENCES dbo.M_Product(PrID),
        ProductName nvarchar(100) NOT NULL,
        OccurredAt datetimeoffset NOT NULL,
        Kind int NOT NULL,
        [Before] int NULL, [After] int NULL,
        Reason nvarchar(240) NOT NULL CONSTRAINT DF_InventoryActivityReason DEFAULT N'',
        ActorId int NOT NULL, ActorOfficeId int NOT NULL, TransactionOfficeId int NULL,
        ActorName nvarchar(100) NOT NULL, ApproverId int NULL,
        OrderId int NULL, ReceiptId int NULL,
        CONSTRAINT UQ_InventoryActivityBatch UNIQUE (BatchId, ProductId)
    );
END;
IF COL_LENGTH('dbo.T_InventoryActivity','ApproverId') IS NULL ALTER TABLE dbo.T_InventoryActivity ADD ApproverId int NULL;
IF COL_LENGTH('dbo.T_InventoryActivity','OrderId') IS NULL ALTER TABLE dbo.T_InventoryActivity ADD OrderId int NULL;
IF COL_LENGTH('dbo.T_InventoryActivity','ReceiptId') IS NULL ALTER TABLE dbo.T_InventoryActivity ADD ReceiptId int NULL;
IF COL_LENGTH('dbo.T_InventoryActivity','TransactionOfficeId') IS NULL ALTER TABLE dbo.T_InventoryActivity ADD TransactionOfficeId int NULL;
EXEC(N'
-- Replace the old checks after adding columns. Compile this batch after the ALTERs.
IF OBJECT_ID(N''dbo.CK_InventoryActivityAdjustment'', N''C'') IS NOT NULL ALTER TABLE dbo.T_InventoryActivity DROP CONSTRAINT CK_InventoryActivityAdjustment;
IF OBJECT_ID(N''dbo.CK_InventoryActivityKind'', N''C'') IS NOT NULL ALTER TABLE dbo.T_InventoryActivity DROP CONSTRAINT CK_InventoryActivityKind;
IF OBJECT_ID(N''dbo.CK_InventoryActivityReference'', N''C'') IS NOT NULL ALTER TABLE dbo.T_InventoryActivity DROP CONSTRAINT CK_InventoryActivityReference;
IF OBJECT_ID(N''dbo.CK_InventoryActivityMovement'', N''C'') IS NOT NULL ALTER TABLE dbo.T_InventoryActivity DROP CONSTRAINT CK_InventoryActivityMovement;
IF OBJECT_ID(N''dbo.CK_InventoryActivityApprover'', N''C'') IS NOT NULL ALTER TABLE dbo.T_InventoryActivity DROP CONSTRAINT CK_InventoryActivityApprover;
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N''dbo.T_InventoryActivity'') AND name=N''ApproverId'' AND is_nullable=0)
    ALTER TABLE dbo.T_InventoryActivity ALTER COLUMN ApproverId int NULL;
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N''dbo.T_InventoryActivity'') AND name=N''TransactionOfficeId'' AND is_nullable=0)
    ALTER TABLE dbo.T_InventoryActivity ALTER COLUMN TransactionOfficeId int NULL;

-- Only migrate the exact formats written by the old application. Keep Reason intact.
;WITH Parsed AS (
    SELECT a.Id, a.ProductId,
        SUBSTRING(a.Reason, LEN(N''注文確定 CH-'')+1,
            CASE WHEN CHARINDEX(N'' / 注文ID '', a.Reason)>LEN(N''注文確定 CH-'')
                 THEN CHARINDEX(N'' / 注文ID '', a.Reason)-LEN(N''注文確定 CH-'')-1 ELSE 0 END) AS CodeId,
        SUBSTRING(a.Reason, CHARINDEX(N'' / 注文ID '', a.Reason)+(DATALENGTH(N'' / 注文ID '')/2), 240) AS RawId
    FROM dbo.T_InventoryActivity a
    WHERE a.Kind=4 AND a.OrderId IS NULL AND a.ReceiptId IS NULL
      AND a.Reason LIKE N''注文確定 CH-% / 注文ID %''
), Candidates AS (
    SELECT p.Id, p.ProductId, c.ChID, c.SoID,
        COUNT(*) OVER (PARTITION BY c.ChID,p.ProductId) AS Matches
    FROM Parsed p
    JOIN dbo.T_Chumon c ON c.ChID=TRY_CONVERT(int,p.RawId) AND c.ChID=TRY_CONVERT(int,p.CodeId)
    JOIN dbo.M_SalesOffice s ON s.SoID=c.SoID
    WHERE p.RawId=CONVERT(nvarchar(20),c.ChID) AND p.CodeId NOT LIKE N''%[^0-9]%'' AND LEN(p.CodeId)>0
)
UPDATE a SET OrderId=c.ChID, TransactionOfficeId=c.SoID
FROM dbo.T_InventoryActivity a JOIN Candidates c ON c.Id=a.Id
WHERE c.Matches=1 AND NOT EXISTS (
    SELECT 1 FROM dbo.T_InventoryActivity existing WHERE existing.OrderId=c.ChID AND existing.ProductId=c.ProductId);

-- RegisteredOfficeId may be absent in an older purchase schema.
IF COL_LENGTH(N''dbo.T_Hattyu'',N''RegisteredOfficeId'') IS NOT NULL
BEGIN
    EXEC(N''
;WITH Parsed AS (
    SELECT a.Id, a.ProductId,
        SUBSTRING(a.Reason, (DATALENGTH(N''''棚入れ確定 入庫ID '''')/2)+1,
            CASE WHEN CHARINDEX(N'''' / 発注ID '''', a.Reason)>(DATALENGTH(N''''棚入れ確定 入庫ID '''')/2)
                 THEN CHARINDEX(N'''' / 発注ID '''', a.Reason)-(DATALENGTH(N''''棚入れ確定 入庫ID '''')/2)-1 ELSE 0 END) AS RawId,
        SUBSTRING(a.Reason, CHARINDEX(N'''' / 発注ID '''', a.Reason)+(DATALENGTH(N'''' / 発注ID '''')/2), 240) AS PurchaseId
    FROM dbo.T_InventoryActivity a
    WHERE a.Kind=3 AND a.ReceiptId IS NULL AND a.OrderId IS NULL
      AND a.Reason LIKE N''''棚入れ確定 入庫ID % / 発注ID %''''
), Candidates AS (
    SELECT p.Id, p.ProductId, w.WaID, h.RegisteredOfficeId,
        COUNT(*) OVER (PARTITION BY w.WaID,p.ProductId) AS Matches
    FROM Parsed p
    JOIN dbo.T_Warehousing w ON w.WaID=TRY_CONVERT(int,p.RawId) AND w.WaID>0
    JOIN dbo.T_Hattyu h ON h.HaID=w.HaID AND h.HaID=TRY_CONVERT(int,p.PurchaseId)
    JOIN dbo.M_SalesOffice s ON s.SoID=h.RegisteredOfficeId
    WHERE p.RawId=CONVERT(nvarchar(20),w.WaID) AND p.PurchaseId=CONVERT(nvarchar(20),h.HaID)
)
UPDATE a SET ReceiptId=c.WaID, TransactionOfficeId=c.RegisteredOfficeId
FROM dbo.T_InventoryActivity a JOIN Candidates c ON c.Id=a.Id
WHERE c.Matches=1 AND NOT EXISTS (
    SELECT 1 FROM dbo.T_InventoryActivity existing WHERE existing.ReceiptId=c.WaID AND existing.ProductId=c.ProductId);
-- Refresh scopes for already linked records from their authoritative transaction.
UPDATE a SET TransactionOfficeId=s.SoID
FROM dbo.T_InventoryActivity a
LEFT JOIN dbo.T_Warehousing w ON w.WaID=a.ReceiptId
LEFT JOIN dbo.T_Hattyu h ON h.HaID=w.HaID
LEFT JOIN dbo.M_SalesOffice s ON s.SoID=h.RegisteredOfficeId
WHERE a.Kind=3 AND a.ReceiptId IS NOT NULL;
'');
END
ELSE
    UPDATE dbo.T_InventoryActivity SET TransactionOfficeId=NULL WHERE Kind=3;
UPDATE a SET TransactionOfficeId=s.SoID
FROM dbo.T_InventoryActivity a
LEFT JOIN dbo.T_Chumon c ON c.ChID=a.OrderId
LEFT JOIN dbo.M_SalesOffice s ON s.SoID=c.SoID
WHERE a.Kind=4 AND a.OrderId IS NOT NULL;
-- Unknown transaction offices must never be exposed to logistics viewers.
UPDATE dbo.T_InventoryActivity SET TransactionOfficeId=NULL
WHERE (Kind=3 AND ReceiptId IS NULL) OR (Kind=4 AND OrderId IS NULL);

ALTER TABLE dbo.T_InventoryActivity ADD CONSTRAINT CK_InventoryActivityKind CHECK (Kind IN (0,1,2,3,4));
-- Existing unresolvable rows remain intact. These checks apply to new writes.
ALTER TABLE dbo.T_InventoryActivity WITH NOCHECK ADD CONSTRAINT CK_InventoryActivityReference CHECK (
    (Kind=3 AND ReceiptId IS NOT NULL AND ReceiptId>0 AND OrderId IS NULL AND TransactionOfficeId IS NOT NULL)
 OR (Kind=4 AND OrderId IS NOT NULL AND OrderId>0 AND ReceiptId IS NULL AND TransactionOfficeId IS NOT NULL)
 OR (Kind NOT IN (3,4) AND OrderId IS NULL AND ReceiptId IS NULL));
ALTER TABLE dbo.T_InventoryActivity WITH NOCHECK ADD CONSTRAINT CK_InventoryActivityMovement CHECK (
    Kind NOT IN (3,4) OR ([Before] IS NOT NULL AND [After] IS NOT NULL AND [Before]>=0 AND [After]>=0 AND [Before]<>[After]));
ALTER TABLE dbo.T_InventoryActivity WITH NOCHECK ADD CONSTRAINT CK_InventoryActivityApprover CHECK (
    Kind<>0 OR (ApproverId IS NOT NULL AND ApproverId<>ActorId AND LEN(LTRIM(RTRIM(Reason)))>0));
IF OBJECT_ID(N''dbo.FK_InventoryActivity_Order'',N''F'') IS NULL
    ALTER TABLE dbo.T_InventoryActivity WITH NOCHECK ADD CONSTRAINT FK_InventoryActivity_Order FOREIGN KEY (OrderId) REFERENCES dbo.T_Chumon(ChID);
IF OBJECT_ID(N''dbo.FK_InventoryActivity_Receipt'',N''F'') IS NULL
    ALTER TABLE dbo.T_InventoryActivity WITH NOCHECK ADD CONSTRAINT FK_InventoryActivity_Receipt FOREIGN KEY (ReceiptId) REFERENCES dbo.T_Warehousing(WaID);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N''dbo.T_InventoryActivity'') AND name=N''UX_InventoryActivity_OrderProduct'')
    CREATE UNIQUE INDEX UX_InventoryActivity_OrderProduct ON dbo.T_InventoryActivity(OrderId,ProductId) WHERE OrderId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N''dbo.T_InventoryActivity'') AND name=N''UX_InventoryActivity_ReceiptProduct'')
    CREATE UNIQUE INDEX UX_InventoryActivity_ReceiptProduct ON dbo.T_InventoryActivity(ReceiptId,ProductId) WHERE ReceiptId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N''dbo.T_InventoryActivity'') AND name=N''IX_InventoryActivity_ProductKindDate'')
    CREATE INDEX IX_InventoryActivity_ProductKindDate ON dbo.T_InventoryActivity(ProductId,Kind,OccurredAt DESC,Id DESC);
');
COMMIT TRANSACTION;
