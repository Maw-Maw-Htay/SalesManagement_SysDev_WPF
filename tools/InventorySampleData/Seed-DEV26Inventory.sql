-- Explicit DEV26 sample fixture only. Never invoked by application startup.
-- Preview is the default. Apply requires a verified copy-only backup from this database.
SET NOCOUNT ON;
SET XACT_ABORT ON;
DECLARE @Apply bit = $(Apply);
DECLARE @BackupPath nvarchar(4000) = N'$(BackupPath)';
IF SERVERPROPERTY('IsLocalDB') <> 1 OR
   (DB_NAME() <> N'SalesManagement' AND DB_NAME() NOT LIKE N'SalesManagement[_]InventorySampleChecks[_]%')
    THROW 51000, N'Only the approved local development catalog or an isolated inventory test copy is supported.', 1;
IF OBJECT_ID(N'dbo.T_InventoryActivity',N'U') IS NULL
    THROW 51000, N'Existing inventory history is required for consistency checks. This script does not change schemas.', 1;
IF @Apply=1 AND NOT EXISTS (
    SELECT 1 FROM msdb.dbo.backupset b JOIN msdb.dbo.backupmediafamily m ON m.media_set_id=b.media_set_id
    WHERE b.database_name=DB_NAME() AND b.type='D' AND b.is_copy_only=1 AND b.has_backup_checksums=1
      AND b.backup_finish_date>=DATEADD(hour,-1,GETDATE()) AND m.physical_device_name=@BackupPath)
    THROW 51000, N'A recent checksummed copy-only backup of this database is required.', 1;
IF @Apply=1
BEGIN
    DECLARE @Verify nvarchar(max)=N'RESTORE VERIFYONLY FROM DISK=N'''+REPLACE(@BackupPath,N'''',N'''''')+N''' WITH CHECKSUM;';
    EXEC sys.sp_executesql @Verify;
END;

CREATE TABLE #Profile(Model nvarchar(50) PRIMARY KEY,Jan nvarchar(50) UNIQUE,Safety int,Opening int);
INSERT #Profile(Model,Jan,Safety,Opening) VALUES
(N'DEV26-PC001',N'4902602600014',8,36),
(N'DEV26-PC002',N'4902602600021',8,24),
(N'DEV26-PC003',N'4902602600038',8,32),
(N'DEV26-PC004',N'4902602600045',5,12),
(N'DEV26-PC005',N'4902602600052',6,18),
(N'DEV26-PC006',N'4902602600069',6,16),
(N'DEV26-PC007',N'4902602600076',4,8),
(N'DEV26-PC008',N'4902602600083',10,28),
(N'DEV26-PC009',N'4902602600090',8,24),
(N'DEV26-PC010',N'4902602600106',6,18),
(N'DEV26-PC011',N'4902602600113',10,30),
(N'DEV26-PC012',N'4902602600120',12,48),
(N'DEV26-PC013',N'4902602600137',12,36),
(N'DEV26-PC014',N'4902602600144',12,48),
(N'DEV26-PC015',N'4902602600151',15,60),
(N'DEV26-PC016',N'4902602600168',15,45),
(N'DEV26-PC017',N'4902602600175',10,24),
(N'DEV26-PC018',N'4902602600182',8,4),
(N'DEV26-PC019',N'4902602600199',6,3),
(N'DEV26-PC020',N'4902602600205',6,2),
(N'DEV26-PC021',N'4902602600212',4,0),
(N'DEV26-PC022',N'4902602600229',4,10),
(N'DEV26-PC023',N'4902602600236',20,80),
(N'DEV26-PC024',N'4902602600243',10,24),
(N'DEV26-PC025',N'4902602600250',8,16),
(N'DEV26-PC026',N'4902602600267',6,12),
(N'DEV26-PC027',N'4902602600274',8,20),
(N'DEV26-PC028',N'4902602600281',10,24),
(N'DEV26-PC029',N'4902602600298',10,0),
(N'DEV26-PC030',N'4902602600304',4,0);
-- Safety stock is M_Product.PrSafetyStock, NOT a T_Stock column. Do not update it here.
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
BEGIN TRANSACTION;
BEGIN TRY
    SELECT StID,PrID,StQuantity,StFlag INTO #BeforeStock FROM dbo.T_Stock WITH(TABLOCKX,HOLDLOCK);
    IF (SELECT COUNT(*) FROM #Profile f JOIN dbo.M_Product p WITH(UPDLOCK,HOLDLOCK)
        ON p.PrModelNumber=f.Model AND p.PrJcode=f.Jan AND p.PrSafetyStock=f.Safety AND p.PrFlag=0)<>30
        THROW 51000, N'DEV26 master identity, safety thresholds or visibility differs from the documented sample fixture. No changes made.', 1;
    IF EXISTS(SELECT p.PrModelNumber FROM #Profile f JOIN dbo.M_Product p ON p.PrModelNumber=f.Model GROUP BY p.PrModelNumber HAVING COUNT(*)<>1)
        THROW 51000, N'Duplicate DEV26 models are ambiguous. No changes made.', 1;
    SELECT p.PrID,f.Model,f.Jan,f.Safety,f.Opening INTO #Missing
    FROM #Profile f JOIN dbo.M_Product p ON p.PrModelNumber=f.Model AND p.PrJcode=f.Jan
    WHERE NOT EXISTS(SELECT 1 FROM dbo.T_Stock s WHERE s.PrID=p.PrID);
    -- A missing current balance cannot be invented after stock-changing transactions.
    IF EXISTS(SELECT 1 FROM #Missing m WHERE
        EXISTS(SELECT 1 FROM dbo.T_InventoryActivity a WHERE a.ProductId=m.PrID)
        OR EXISTS(SELECT 1 FROM dbo.T_ChumonDetail d JOIN dbo.T_Chumon h ON h.ChID=d.ChID WHERE d.PrID=m.PrID AND h.ChStateFlag<>0)
        OR EXISTS(SELECT 1 FROM dbo.T_WarehousingDetail d JOIN dbo.T_Warehousing h ON h.WaID=d.WaID WHERE d.PrID=m.PrID AND h.WaShelfFlag<>0)
        OR EXISTS(SELECT 1 FROM dbo.T_SyukkoDetail d WHERE d.PrID=m.PrID)
        OR EXISTS(SELECT 1 FROM dbo.T_ArrivalDetail d WHERE d.PrID=m.PrID)
        OR EXISTS(SELECT 1 FROM dbo.T_ShipmentDetail d WHERE d.PrID=m.PrID)
        OR EXISTS(SELECT 1 FROM dbo.T_SaleDetail d WHERE d.PrID=m.PrID))
        THROW 51000, N'Missing sample stock has posted transactions, downstream documents or recorded movements. Reconcile it manually; no rows created.', 1;
    SELECT m.PrID,m.Model,m.Jan,m.Safety AS SafetyStock,m.Opening AS DocumentedOpeningQuantity,
        0 AS PostedReceiptQuantity,0 AS ConfirmedOrderQuantity,0 AS RecordedMovementDelta
    FROM #Missing m ORDER BY m.PrID;
    DECLARE @Created int=0;
    IF @Apply=1
    BEGIN
        INSERT dbo.T_Stock(PrID,StQuantity,StFlag)
        SELECT PrID,Opening,0 FROM #Missing;
        SET @Created=@@ROWCOUNT;
        IF EXISTS(SELECT StID,PrID,StQuantity,StFlag FROM #BeforeStock
                  EXCEPT SELECT StID,PrID,StQuantity,StFlag FROM dbo.T_Stock)
            THROW 51000, N'An existing stock row changed. Rolling back.', 1;
        IF EXISTS(SELECT 1 FROM #Missing m WHERE (SELECT COUNT(*) FROM dbo.T_Stock s WHERE s.PrID=m.PrID)<>1
                  OR NOT EXISTS(SELECT 1 FROM dbo.T_Stock s WHERE s.PrID=m.PrID AND s.StQuantity=m.Opening AND s.StFlag=0))
            THROW 51000, N'Inserted balances do not match the fixture or contain duplicates. Rolling back.', 1;
    END;
    SELECT DB_NAME() AS DatabaseName,@Apply AS Applied,COUNT(*) AS MissingBefore,@Created AS Created FROM #Missing;
    SELECT COUNT(*) AS ProfileProducts,
        SUM(CASE WHEN x.StockRows=0 THEN 1 ELSE 0 END) AS MissingAfter,
        SUM(CASE WHEN x.StockRows>1 THEN 1 ELSE 0 END) AS DuplicateProducts,
        SUM(CASE WHEN x.ActiveRows=1 AND x.Quantity>=0 THEN 1 ELSE 0 END) AS ValidActiveProducts
    FROM #Profile f JOIN dbo.M_Product p ON p.PrModelNumber=f.Model AND p.PrJcode=f.Jan
    OUTER APPLY(SELECT COUNT(*) StockRows,SUM(CASE WHEN s.StFlag=0 THEN 1 ELSE 0 END) ActiveRows,
        MAX(CASE WHEN s.StFlag=0 THEN s.StQuantity END) Quantity FROM dbo.T_Stock s WHERE s.PrID=p.PrID) x;
    COMMIT;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT>0 ROLLBACK;
    THROW;
END CATCH;
