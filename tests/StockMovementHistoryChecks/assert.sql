IF $(Version)=29
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.T_InventoryActivity WHERE Kind=0 AND Reason=N'棚卸差異'
        AND ApproverId=11 AND [Before]=10 AND [After]=12 AND ActorId=10 AND ActorOfficeId=1)
        THROW 51000, N'PR29 adjustment lost', 1;
END
ELSE
BEGIN
    IF (SELECT COUNT(*) FROM dbo.T_InventoryActivity)<>4 THROW 51000, N'Legacy row count changed', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.T_InventoryActivity WHERE Kind=4 AND OrderId=101 AND TransactionOfficeId=2
        AND Reason=N'注文確定 CH-000101 / 注文ID 101') THROW 51000, N'Order migration failed', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.T_InventoryActivity WHERE Kind=3 AND ReceiptId=201 AND TransactionOfficeId=2
        AND ActorOfficeId=1 AND Reason=N'棚入れ確定 入庫ID 201 / 発注ID 301') THROW 51000, N'Receipt migration failed', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.T_InventoryActivity WHERE Kind=3 AND ReceiptId IS NULL AND TransactionOfficeId IS NULL
        AND Reason=N'棚入れ確定 入庫ID 202 / 発注ID 302') THROW 51000, N'Unknown office lost', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.T_InventoryActivity WHERE Kind=4 AND OrderId IS NULL AND TransactionOfficeId IS NULL
        AND Reason=N'注文確定 CH-000999 / 注文ID 999') THROW 51000, N'Unknown order lost', 1;
    -- Same predicates as BusinessHistoryService, including administrator access to unknown offices.
    IF (SELECT COUNT(*) FROM dbo.T_InventoryActivity WHERE Kind=3 AND TransactionOfficeId=2)<>1
        THROW 51000, N'Osaka logistics visibility failed', 1;
    IF (SELECT COUNT(*) FROM dbo.T_InventoryActivity WHERE Kind=3 AND TransactionOfficeId=1)<>0
        THROW 51000, N'Tokyo logistics visibility failed', 1;
    IF (SELECT COUNT(*) FROM dbo.T_InventoryActivity WHERE Kind=3 AND (1=1 OR TransactionOfficeId=1))<>2
        THROW 51000, N'Administrator visibility failed', 1;
END;
