-- New rows must have valid references, and duplicate transaction/product pairs must fail.
BEGIN TRY
    INSERT dbo.T_InventoryActivity
        (BatchId,ProductId,ProductName,OccurredAt,Kind,[Before],[After],Reason,ActorId,ActorOfficeId,ActorName,TransactionOfficeId)
    VALUES (NEWID(),2,N'商品',SYSDATETIMEOFFSET(),4,12,10,N'',10,1,N'東京管理者',2);
    THROW 51000, N'Missing order accepted', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER()<>547 THROW;
END CATCH;
BEGIN TRY
    INSERT dbo.T_InventoryActivity
        (BatchId,ProductId,ProductName,OccurredAt,Kind,[Before],[After],Reason,ActorId,ActorOfficeId,ActorName,TransactionOfficeId,ReceiptId)
    VALUES (NEWID(),2,N'商品',SYSDATETIMEOFFSET(),3,10,12,N'',10,1,N'東京管理者',2,999);
    THROW 51000, N'Invalid receipt accepted', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER()<>547 THROW;
END CATCH;
IF $(Version)=30
BEGIN
    BEGIN TRY
        INSERT dbo.T_InventoryActivity
            (BatchId,ProductId,ProductName,OccurredAt,Kind,[Before],[After],Reason,ActorId,ActorOfficeId,ActorName,TransactionOfficeId,OrderId)
        VALUES (NEWID(),1,N'商品',SYSDATETIMEOFFSET(),4,12,10,N'',10,1,N'東京管理者',2,101);
        THROW 51000, N'Duplicate order accepted', 1;
    END TRY
    BEGIN CATCH
        IF ERROR_NUMBER() NOT IN (2601,2627) THROW;
    END CATCH;
    BEGIN TRY
        INSERT dbo.T_InventoryActivity
            (BatchId,ProductId,ProductName,OccurredAt,Kind,[Before],[After],Reason,ActorId,ActorOfficeId,ActorName,TransactionOfficeId,ReceiptId)
        VALUES (NEWID(),1,N'商品',SYSDATETIMEOFFSET(),3,10,12,N'',10,1,N'東京管理者',2,201);
        THROW 51000, N'Duplicate receipt accepted', 1;
    END TRY
    BEGIN CATCH
        IF ERROR_NUMBER() NOT IN (2601,2627) THROW;
    END CATCH;
END;
INSERT dbo.T_InventoryActivity
    (BatchId,ProductId,ProductName,OccurredAt,Kind,[Before],[After],Reason,ActorId,ActorOfficeId,ActorName,TransactionOfficeId,OrderId)
VALUES (NEWID(),2,N'商品',SYSDATETIMEOFFSET(),4,12,10,N'',10,1,N'東京管理者',2,101);
INSERT dbo.T_InventoryActivity
    (BatchId,ProductId,ProductName,OccurredAt,Kind,[Before],[After],Reason,ActorId,ActorOfficeId,ActorName,TransactionOfficeId,ReceiptId)
VALUES (NEWID(),2,N'商品',SYSDATETIMEOFFSET(),3,10,12,N'',10,1,N'東京管理者',2,201);
INSERT dbo.T_InventoryActivity
    (BatchId,ProductId,ProductName,OccurredAt,Kind,[Before],[After],Reason,ActorId,ActorOfficeId,ActorName,TransactionOfficeId,ApproverId)
VALUES (NEWID(),3,N'商品',SYSDATETIMEOFFSET(),0,10,12,N'棚卸差異',10,1,N'東京管理者',1,11);
