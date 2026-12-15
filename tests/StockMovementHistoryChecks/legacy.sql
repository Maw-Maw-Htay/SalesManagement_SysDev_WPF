-- Actor 10 belongs to Tokyo (1). The transaction belongs to Osaka (2).
IF $(Version)=29
    EXEC(N'INSERT dbo.T_InventoryActivity
        (BatchId,ProductId,ProductName,OccurredAt,Kind,[Before],[After],Reason,ActorId,ActorOfficeId,ActorName,ApproverId)
        VALUES (NEWID(),1,N''商品'',SYSDATETIMEOFFSET(),0,10,12,N''棚卸差異'',10,1,N''東京管理者'',11)');
ELSE
BEGIN
    INSERT dbo.T_InventoryActivity
        (BatchId,ProductId,ProductName,OccurredAt,Kind,[Before],[After],Reason,ActorId,ActorOfficeId,ActorName)
    VALUES
        (NEWID(),1,N'商品',SYSDATETIMEOFFSET(),4,12,10,N'注文確定 CH-000101 / 注文ID 101',10,1,N'東京管理者'),
        (NEWID(),1,N'商品',SYSDATETIMEOFFSET(),3,10,12,N'棚入れ確定 入庫ID 201 / 発注ID 301',10,1,N'東京管理者'),
        (NEWID(),2,N'商品',SYSDATETIMEOFFSET(),3,10,12,N'棚入れ確定 入庫ID 202 / 発注ID 302',10,1,N'東京管理者'),
        (NEWID(),3,N'商品',SYSDATETIMEOFFSET(),4,12,10,N'注文確定 CH-000999 / 注文ID 999',10,1,N'東京管理者');
END;
