CREATE TABLE [M_MajorClassification] (
    [McID] int NOT NULL IDENTITY,
    [McName] nvarchar(50) NOT NULL,
    [McFlag] int NOT NULL,
    [McHidden] nvarchar(max) NULL,
    CONSTRAINT [PK__M_MajorC__27B1E232B6CE2E6D] PRIMARY KEY ([McID])
);
GO


CREATE TABLE [M_Maker] (
    [MaID] int NOT NULL IDENTITY,
    [MaName] nvarchar(50) NOT NULL,
    [MaAddress] nvarchar(50) NOT NULL,
    [MaPhone] nvarchar(13) NOT NULL,
    [MaPostal] nvarchar(7) NOT NULL,
    [MaFAX] nvarchar(13) NOT NULL,
    [MaFlag] int NOT NULL,
    [MaHidden] nvarchar(max) NULL,
    CONSTRAINT [PK__M_Maker__2725BF40FEBFC979] PRIMARY KEY ([MaID])
);
GO


CREATE TABLE [M_Position] (
    [PoID] int NOT NULL IDENTITY,
    [PoName] nvarchar(50) NOT NULL,
    [PoFlag] int NOT NULL,
    [PoHidden] nvarchar(max) NULL,
    CONSTRAINT [PK__M_Positi__A4C01F9E8A03A2CA] PRIMARY KEY ([PoID])
);
GO


CREATE TABLE [M_SalesOffice] (
    [SoID] int NOT NULL IDENTITY,
    [SoName] nvarchar(50) NOT NULL,
    [SoAddress] nvarchar(50) NOT NULL,
    [SoPhone] nvarchar(13) NOT NULL,
    [SoPostal] nvarchar(7) NOT NULL,
    [SoFAX] nvarchar(13) NOT NULL,
    [SoFlag] int NOT NULL,
    [SoHidden] nvarchar(max) NULL,
    CONSTRAINT [PK__M_SalesO__BC3C9374243FA851] PRIMARY KEY ([SoID])
);
GO


CREATE TABLE [T_EmployeeAssignmentHistory] (
    [Id] bigint NOT NULL IDENTITY,
    [EmployeeId] int NOT NULL,
    [EmployeeName] nvarchar(50) NOT NULL,
    [RecordedAt] datetimeoffset NOT NULL,
    [ActorEmployeeId] int NOT NULL,
    [ActorName] nvarchar(50) NOT NULL,
    [BeforeOfficeId] int NULL,
    [BeforeOfficeName] nvarchar(50) NULL,
    [AfterOfficeId] int NOT NULL,
    [AfterOfficeName] nvarchar(50) NOT NULL,
    [BeforePositionId] int NULL,
    [BeforeRoleName] nvarchar(50) NULL,
    [AfterPositionId] int NOT NULL,
    [AfterRoleName] nvarchar(50) NOT NULL,
    [Operation] nvarchar(24) NOT NULL,
    CONSTRAINT [PK_T_EmployeeAssignmentHistory] PRIMARY KEY ([Id])
);
GO


CREATE TABLE [T_OrderOperationHistory] (
    [Id] bigint NOT NULL IDENTITY,
    [RecordedAt] datetimeoffset NOT NULL,
    [Operation] nvarchar(40) NOT NULL,
    [OrderId] int NOT NULL,
    [CustomerId] int NOT NULL,
    [CustomerName] nvarchar(100) NOT NULL,
    [OfficeId] int NOT NULL,
    [BeforeState] int NULL,
    [AfterState] int NULL,
    [BeforeManagement] int NULL,
    [AfterManagement] int NULL,
    [Details] nvarchar(max) NOT NULL,
    [ActorEmployeeId] int NULL,
    [ActorName] nvarchar(100) NOT NULL,
    [ActorOfficeName] nvarchar(100) NOT NULL,
    CONSTRAINT [PK_T_OrderOperationHistory] PRIMARY KEY ([Id])
);
GO


CREATE TABLE [M_SmallClassification] (
    [ScID] int NOT NULL IDENTITY,
    [McID] int NOT NULL,
    [ScName] nvarchar(50) NOT NULL,
    [ScFlag] int NOT NULL,
    [ScHidden] nvarchar(max) NULL,
    CONSTRAINT [PK__M_SmallC__ACB791BA805D9A7F] PRIMARY KEY ([ScID]),
    CONSTRAINT [FK_M_SmallClassification_ToM_MajorClassification] FOREIGN KEY ([McID]) REFERENCES [M_MajorClassification] ([McID])
);
GO


CREATE TABLE [M_Client] (
    [ClID] int NOT NULL IDENTITY,
    [SoID] int NOT NULL,
    [ClName] nvarchar(50) NOT NULL,
    [ClAddress] nvarchar(50) NOT NULL,
    [ClPhone] nvarchar(13) NOT NULL,
    [ClPostal] nvarchar(7) NOT NULL,
    [ClFAX] nvarchar(13) NOT NULL,
    [ClFlag] int NOT NULL,
    [ClHidden] nvarchar(max) NULL,
    CONSTRAINT [PK__M_Client__B1FCF8D58C35E4D2] PRIMARY KEY ([ClID]),
    CONSTRAINT [FK_M_Client_ToM_SalesOffice] FOREIGN KEY ([SoID]) REFERENCES [M_SalesOffice] ([SoID])
);
GO


CREATE TABLE [M_Employee] (
    [EmID] int NOT NULL,
    [EmName] nvarchar(50) NOT NULL,
    [SoID] int NOT NULL,
    [PoID] int NOT NULL,
    [EmHiredate] date NOT NULL,
    [EmPassword] nvarchar(10) NOT NULL,
    [EmPasswordHash] nvarchar(255) NULL,
    [EmPhone] nvarchar(13) NOT NULL,
    [EmFlag] int NOT NULL,
    [EmHidden] nvarchar(max) NULL,
    CONSTRAINT [PK__M_Employ__DCB5BEC24482B998] PRIMARY KEY ([EmID]),
    CONSTRAINT [FK_M_Employee_ToM_Position] FOREIGN KEY ([PoID]) REFERENCES [M_Position] ([PoID]),
    CONSTRAINT [FK_M_Employee_ToM_SalesOffice] FOREIGN KEY ([SoID]) REFERENCES [M_SalesOffice] ([SoID])
);
GO


CREATE TABLE [M_Product] (
    [PrID] int NOT NULL IDENTITY,
    [MaID] int NOT NULL,
    [PrName] nvarchar(50) NOT NULL,
    [Price] decimal(9,0) NOT NULL,
    [PrJCode] nvarchar(13) NULL,
    [PrSafetyStock] int NOT NULL,
    [ScID] int NOT NULL,
    [PrModelNumber] nvarchar(20) NOT NULL,
    [PrColor] nvarchar(20) NOT NULL,
    [PrReleaseDate] date NOT NULL,
    [PrFlag] int NOT NULL,
    [PrHidden] nvarchar(max) NULL,
    CONSTRAINT [PK__M_Produc__A5021A4FEB48A98E] PRIMARY KEY ([PrID]),
    CONSTRAINT [FK_M_Product_ToM_Maker] FOREIGN KEY ([MaID]) REFERENCES [M_Maker] ([MaID]),
    CONSTRAINT [FK_M_Product_ToM_SmallClassification] FOREIGN KEY ([ScID]) REFERENCES [M_SmallClassification] ([ScID])
);
GO


CREATE TABLE [T_Hattyu] (
    [HaID] int NOT NULL IDENTITY,
    [MaID] int NOT NULL,
    [EmID] int NOT NULL,
    [RegisteredOfficeId] int NULL,
    [HaDate] date NOT NULL,
    [WaWarehouseFlag] int NULL,
    [HaFlag] int NOT NULL,
    [HaHidden] nvarchar(max) NULL,
    CONSTRAINT [PK_T_Hattyu] PRIMARY KEY ([HaID]),
    CONSTRAINT [FK_T_Hattyu_ToM_Employee] FOREIGN KEY ([EmID]) REFERENCES [M_Employee] ([EmID]),
    CONSTRAINT [FK_T_Hattyu_ToM_Maker] FOREIGN KEY ([MaID]) REFERENCES [M_Maker] ([MaID])
);
GO


CREATE TABLE [T_Order] (
    [OrID] int NOT NULL IDENTITY,
    [SoID] int NOT NULL,
    [EmID] int NOT NULL,
    [ClID] int NOT NULL,
    [ClCharge] nvarchar(50) NULL,
    [OrDate] date NOT NULL,
    [OrDeliveryDate] date NULL,
    [OrStateFlag] int NULL,
    [OrFlag] int NOT NULL,
    [OrHidden] nvarchar(max) NULL,
    CONSTRAINT [PK__T_Order__E1649648FAE4D6E9] PRIMARY KEY ([OrID]),
    CONSTRAINT [FK_T_Order_ToM_Client] FOREIGN KEY ([ClID]) REFERENCES [M_Client] ([ClID]),
    CONSTRAINT [FK_T_Order_ToM_Employee] FOREIGN KEY ([EmID]) REFERENCES [M_Employee] ([EmID]),
    CONSTRAINT [FK_T_Order_ToM_SalesOffice] FOREIGN KEY ([SoID]) REFERENCES [M_SalesOffice] ([SoID])
);
GO


CREATE TABLE [T_Stock] (
    [StID] int NOT NULL IDENTITY,
    [PrID] int NOT NULL,
    [StQuantity] int NOT NULL,
    [StFlag] int NOT NULL,
    CONSTRAINT [PK__T_Stock__C33CEFE204B2DFA6] PRIMARY KEY ([StID]),
    CONSTRAINT [FK_T_Stock_ToM_Product] FOREIGN KEY ([PrID]) REFERENCES [M_Product] ([PrID])
);
GO


CREATE TABLE [T_HattyuDetail] (
    [HaDetailID] int NOT NULL IDENTITY,
    [HaID] int NOT NULL,
    [PrID] int NOT NULL,
    [HaQuantity] int NOT NULL,
    CONSTRAINT [PK_T_HattyuDetail] PRIMARY KEY ([HaDetailID]),
    CONSTRAINT [FK_T_HattyuDetail_ToM_Product] FOREIGN KEY ([PrID]) REFERENCES [M_Product] ([PrID]),
    CONSTRAINT [FK_T_HattyuDetail_ToT_Hattyu] FOREIGN KEY ([HaID]) REFERENCES [T_Hattyu] ([HaID])
);
GO


CREATE TABLE [T_Warehousing] (
    [WaID] int NOT NULL IDENTITY,
    [HaID] int NOT NULL,
    [EmID] int NULL,
    [WaDate] date NULL,
    [WaShelfFlag] int NULL,
    [WaHidden] nvarchar(max) NULL,
    [WaFlag] int NOT NULL,
    CONSTRAINT [PK_T_Warehousing] PRIMARY KEY ([WaID]),
    CONSTRAINT [FK_T_Warehousing_ToM_Employee] FOREIGN KEY ([EmID]) REFERENCES [M_Employee] ([EmID]) ON DELETE CASCADE,
    CONSTRAINT [FK_T_Warehousing_ToT_Hattyu] FOREIGN KEY ([HaID]) REFERENCES [T_Hattyu] ([HaID])
);
GO


CREATE TABLE [T_Arrival] (
    [ArID] int NOT NULL IDENTITY,
    [SoID] int NOT NULL,
    [EmID] int NULL,
    [ClID] int NOT NULL,
    [OrID] int NOT NULL,
    [ArDate] date NULL,
    [ArStateFlag] int NULL,
    [ArFlag] int NOT NULL,
    [ArHidden] nvarchar(max) NULL,
    CONSTRAINT [PK_T_Arrival] PRIMARY KEY ([ArID]),
    CONSTRAINT [FK_T_Arrival_ToM_Client] FOREIGN KEY ([ClID]) REFERENCES [M_Client] ([ClID]),
    CONSTRAINT [FK_T_Arrival_ToM_Employee] FOREIGN KEY ([EmID]) REFERENCES [M_Employee] ([EmID]),
    CONSTRAINT [FK_T_Arrival_ToM_SalesOffice] FOREIGN KEY ([SoID]) REFERENCES [M_SalesOffice] ([SoID]),
    CONSTRAINT [FK_T_Arrival_ToT_Order] FOREIGN KEY ([OrID]) REFERENCES [T_Order] ([OrID])
);
GO


CREATE TABLE [T_Chumon] (
    [ChID] int NOT NULL IDENTITY,
    [SoID] int NOT NULL,
    [EmID] int NULL,
    [ClID] int NOT NULL,
    [OrID] int NOT NULL,
    [ChDate] date NULL,
    [ChStateFlag] int NULL,
    [ChFlag] int NOT NULL,
    [ChHidden] nvarchar(max) NULL,
    CONSTRAINT [PK__T_Chumon__AF02F0B8EDF28122] PRIMARY KEY ([ChID]),
    CONSTRAINT [FK_T_Chumon_ToM_Client] FOREIGN KEY ([ClID]) REFERENCES [M_Client] ([ClID]),
    CONSTRAINT [FK_T_Chumon_ToM_Employee] FOREIGN KEY ([EmID]) REFERENCES [M_Employee] ([EmID]),
    CONSTRAINT [FK_T_Chumon_ToM_SalesOffice] FOREIGN KEY ([SoID]) REFERENCES [M_SalesOffice] ([SoID]),
    CONSTRAINT [FK_T_Chumon_ToT_Order] FOREIGN KEY ([OrID]) REFERENCES [T_Order] ([OrID])
);
GO


CREATE TABLE [T_OrderDetail] (
    [OrDetailID] int NOT NULL IDENTITY,
    [OrID] int NOT NULL,
    [PrID] int NOT NULL,
    [OrQuantity] int NOT NULL,
    [OrTotalPrice] decimal(10,0) NOT NULL,
    CONSTRAINT [PK__T_OrderD__45EDE90EEC5B2390] PRIMARY KEY ([OrDetailID]),
    CONSTRAINT [FK_T_OrderDetail_ToM_Product] FOREIGN KEY ([PrID]) REFERENCES [M_Product] ([PrID]),
    CONSTRAINT [FK_T_OrderDetail_ToT_Order] FOREIGN KEY ([OrID]) REFERENCES [T_Order] ([OrID])
);
GO


CREATE TABLE [dbo].[T_OrderDraft] (
    [DraftId] uniqueidentifier NOT NULL,
    [EmployeeId] int NOT NULL,
    [ScopeOfficeId] int NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    [FormJson] nvarchar(max) NULL,
    [RegisteredOrderId] int NULL,
    [Version] rowversion NOT NULL,
    CONSTRAINT [PK_T_OrderDraft] PRIMARY KEY ([DraftId]),
    CONSTRAINT [CK_T_OrderDraft_Form] CHECK ([FormJson] IS NULL OR ([RegisteredOrderId] IS NULL AND ISJSON([FormJson]) = 1)),
    CONSTRAINT [FK_T_OrderDraft_M_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [M_Employee] ([EmID]),
    CONSTRAINT [FK_T_OrderDraft_M_SalesOffice_ScopeOfficeId] FOREIGN KEY ([ScopeOfficeId]) REFERENCES [M_SalesOffice] ([SoID]),
    CONSTRAINT [FK_T_OrderDraft_T_Order_RegisteredOrderId] FOREIGN KEY ([RegisteredOrderId]) REFERENCES [T_Order] ([OrID])
);
GO


CREATE TABLE [T_Sale] (
    [SaID] int NOT NULL IDENTITY,
    [ClID] int NOT NULL,
    [SoID] int NOT NULL,
    [EmID] int NOT NULL,
    [OrID] int NOT NULL,
    [SaDate] date NOT NULL,
    [SaHidden] nvarchar(max) NULL,
    [SaFlag] int NOT NULL,
    CONSTRAINT [PK_T_Sale] PRIMARY KEY ([SaID]),
    CONSTRAINT [FK_T_Sale_ToM_Client] FOREIGN KEY ([ClID]) REFERENCES [M_Client] ([ClID]),
    CONSTRAINT [FK_T_Sale_ToM_Employee] FOREIGN KEY ([EmID]) REFERENCES [M_Employee] ([EmID]),
    CONSTRAINT [FK_T_Sale_ToM_SalesOffice] FOREIGN KEY ([SoID]) REFERENCES [M_SalesOffice] ([SoID]),
    CONSTRAINT [FK_T_Sale_ToT_Order] FOREIGN KEY ([OrID]) REFERENCES [T_Order] ([OrID])
);
GO


CREATE TABLE [T_Shipment] (
    [ShID] int NOT NULL IDENTITY,
    [ClID] int NOT NULL,
    [EmID] int NULL,
    [SoID] int NOT NULL,
    [OrID] int NOT NULL,
    [ShStateFlag] int NULL,
    [ShFinishDate] date NULL,
    [ShFlag] int NOT NULL,
    [ShHidden] nvarchar(max) NULL,
    CONSTRAINT [PK_T_Shipment] PRIMARY KEY ([ShID]),
    CONSTRAINT [FK_T_Shipment_ToM_Client] FOREIGN KEY ([ClID]) REFERENCES [M_Client] ([ClID]),
    CONSTRAINT [FK_T_Shipment_ToM_Employee] FOREIGN KEY ([EmID]) REFERENCES [M_Employee] ([EmID]),
    CONSTRAINT [FK_T_Shipment_ToM_SalesOffice] FOREIGN KEY ([SoID]) REFERENCES [M_SalesOffice] ([SoID]),
    CONSTRAINT [FK_T_Shipment_ToT_Order] FOREIGN KEY ([OrID]) REFERENCES [T_Order] ([OrID])
);
GO


CREATE TABLE [T_Syukko] (
    [SyID] int NOT NULL IDENTITY,
    [EmID] int NULL,
    [ClID] int NOT NULL,
    [SoID] int NOT NULL,
    [OrID] int NOT NULL,
    [SyDate] date NULL,
    [SyStateFlag] int NULL,
    [SyFlag] int NOT NULL,
    [SyHidden] nvarchar(max) NULL,
    CONSTRAINT [PK_T_Syukko] PRIMARY KEY ([SyID]),
    CONSTRAINT [FK_T_Syukko_ToM_Client] FOREIGN KEY ([ClID]) REFERENCES [M_Client] ([ClID]),
    CONSTRAINT [FK_T_Syukko_ToM_Employee] FOREIGN KEY ([EmID]) REFERENCES [M_Employee] ([EmID]),
    CONSTRAINT [FK_T_Syukko_ToM_SalesOffice] FOREIGN KEY ([SoID]) REFERENCES [M_SalesOffice] ([SoID]),
    CONSTRAINT [FK_T_Syukko_ToT_Order] FOREIGN KEY ([OrID]) REFERENCES [T_Order] ([OrID])
);
GO


CREATE TABLE [T_WarehousingDetail] (
    [WaDetailID] int NOT NULL IDENTITY,
    [WaID] int NOT NULL,
    [PrID] int NOT NULL,
    [WaQuantity] int NOT NULL,
    CONSTRAINT [PK_T_WarehousingDetail] PRIMARY KEY ([WaDetailID]),
    CONSTRAINT [FK_T_WarehousingDetail_ToM_Product] FOREIGN KEY ([PrID]) REFERENCES [M_Product] ([PrID]),
    CONSTRAINT [FK_T_WarehousingDetail_ToT_Warehousing] FOREIGN KEY ([WaID]) REFERENCES [T_Warehousing] ([WaID])
);
GO


CREATE TABLE [T_ArrivalDetail] (
    [ArDetailID] int NOT NULL IDENTITY,
    [ArID] int NULL,
    [PrID] int NULL,
    [ArQuantity] int NULL,
    CONSTRAINT [PK_T_ArrivalDetail] PRIMARY KEY ([ArDetailID]),
    CONSTRAINT [FK_T_ArrivalDetail_ToM_Product] FOREIGN KEY ([PrID]) REFERENCES [M_Product] ([PrID]),
    CONSTRAINT [FK_T_ArrivalDetail_ToT_Arrival] FOREIGN KEY ([ArID]) REFERENCES [T_Arrival] ([ArID])
);
GO


CREATE TABLE [T_ChumonDetail] (
    [ChDetailID] int NOT NULL IDENTITY,
    [ChID] int NOT NULL,
    [PrID] int NOT NULL,
    [ChQuantity] int NOT NULL,
    CONSTRAINT [PK_T_ChumonDetail] PRIMARY KEY ([ChDetailID]),
    CONSTRAINT [FK_T_ChumonDetail_ToM_Product] FOREIGN KEY ([PrID]) REFERENCES [M_Product] ([PrID]),
    CONSTRAINT [FK_T_ChumonDetail_ToT_Chumon] FOREIGN KEY ([ChID]) REFERENCES [T_Chumon] ([ChID])
);
GO


CREATE TABLE [T_SaleDetail] (
    [SaDetailID] int NOT NULL IDENTITY,
    [SaID] int NOT NULL,
    [PrID] int NOT NULL,
    [SaQuantity] int NOT NULL,
    [SaPrTotalPrice] decimal(10,0) NOT NULL,
    CONSTRAINT [PK_T_SaleDetail] PRIMARY KEY ([SaDetailID]),
    CONSTRAINT [FK_T_SaleDetail_ToM_Product] FOREIGN KEY ([PrID]) REFERENCES [M_Product] ([PrID]),
    CONSTRAINT [FK_T_SaleDetail_ToT_Sale] FOREIGN KEY ([SaID]) REFERENCES [T_Sale] ([SaID])
);
GO


CREATE TABLE [T_ShipmentDetail] (
    [ShDetailID] int NOT NULL IDENTITY,
    [ShID] int NOT NULL,
    [PrID] int NOT NULL,
    [ShQuantity] int NOT NULL,
    CONSTRAINT [PK_T_ShipmentDetail] PRIMARY KEY ([ShDetailID]),
    CONSTRAINT [FK_T_ShipmentDetail_ToM_Product] FOREIGN KEY ([PrID]) REFERENCES [M_Product] ([PrID]),
    CONSTRAINT [FK_T_ShipmentDetail_ToT_Shipment] FOREIGN KEY ([ShID]) REFERENCES [T_Shipment] ([ShID])
);
GO


CREATE TABLE [T_SyukkoDetail] (
    [SyDetailID] int NOT NULL IDENTITY,
    [SyID] int NOT NULL,
    [PrID] int NOT NULL,
    [SyQuantity] int NOT NULL,
    CONSTRAINT [PK_T_SyukkoDetail] PRIMARY KEY ([SyDetailID]),
    CONSTRAINT [FK_T_SyukkoDetail_ToM_Product] FOREIGN KEY ([PrID]) REFERENCES [M_Product] ([PrID]),
    CONSTRAINT [FK_T_SyukkoDetail_ToT_Syukko] FOREIGN KEY ([SyID]) REFERENCES [T_Syukko] ([SyID])
);
GO


CREATE INDEX [IX_M_Client_SoID] ON [M_Client] ([SoID]);
GO


CREATE INDEX [IX_M_Employee_PoID] ON [M_Employee] ([PoID]);
GO


CREATE INDEX [IX_M_Employee_SoID] ON [M_Employee] ([SoID]);
GO


CREATE INDEX [IX_M_Product_MaID] ON [M_Product] ([MaID]);
GO


CREATE INDEX [IX_M_Product_ScID] ON [M_Product] ([ScID]);
GO


CREATE INDEX [IX_M_SmallClassification_McID] ON [M_SmallClassification] ([McID]);
GO


CREATE INDEX [IX_T_Arrival_ClID] ON [T_Arrival] ([ClID]);
GO


CREATE INDEX [IX_T_Arrival_EmID] ON [T_Arrival] ([EmID]);
GO


CREATE INDEX [IX_T_Arrival_OrID] ON [T_Arrival] ([OrID]);
GO


CREATE INDEX [IX_T_Arrival_SoID] ON [T_Arrival] ([SoID]);
GO


CREATE INDEX [IX_T_ArrivalDetail_ArID] ON [T_ArrivalDetail] ([ArID]);
GO


CREATE INDEX [IX_T_ArrivalDetail_PrID] ON [T_ArrivalDetail] ([PrID]);
GO


CREATE INDEX [IX_T_Chumon_ClID] ON [T_Chumon] ([ClID]);
GO


CREATE INDEX [IX_T_Chumon_EmID] ON [T_Chumon] ([EmID]);
GO


CREATE INDEX [IX_T_Chumon_OrID] ON [T_Chumon] ([OrID]);
GO


CREATE INDEX [IX_T_Chumon_SoID] ON [T_Chumon] ([SoID]);
GO


CREATE INDEX [IX_T_ChumonDetail_ChID] ON [T_ChumonDetail] ([ChID]);
GO


CREATE INDEX [IX_T_ChumonDetail_PrID] ON [T_ChumonDetail] ([PrID]);
GO


CREATE INDEX [IX_T_EmployeeAssignmentHistory_EmployeeId_RecordedAt] ON [T_EmployeeAssignmentHistory] ([EmployeeId], [RecordedAt]);
GO


CREATE INDEX [IX_T_Hattyu_EmID] ON [T_Hattyu] ([EmID]);
GO


CREATE INDEX [IX_T_Hattyu_MaID] ON [T_Hattyu] ([MaID]);
GO


CREATE INDEX [IX_T_HattyuDetail_HaID] ON [T_HattyuDetail] ([HaID]);
GO


CREATE INDEX [IX_T_HattyuDetail_PrID] ON [T_HattyuDetail] ([PrID]);
GO


CREATE INDEX [IX_T_Order_ClID] ON [T_Order] ([ClID]);
GO


CREATE INDEX [IX_T_Order_EmID] ON [T_Order] ([EmID]);
GO


CREATE INDEX [IX_T_Order_SoID] ON [T_Order] ([SoID]);
GO


CREATE INDEX [IX_T_OrderDetail_OrID] ON [T_OrderDetail] ([OrID]);
GO


CREATE INDEX [IX_T_OrderDetail_PrID] ON [T_OrderDetail] ([PrID]);
GO


CREATE INDEX [IX_T_OrderDraft_EmployeeId_UpdatedAt] ON [dbo].[T_OrderDraft] ([EmployeeId], [UpdatedAt]);
GO


CREATE INDEX [IX_T_OrderDraft_RegisteredOrderId] ON [dbo].[T_OrderDraft] ([RegisteredOrderId]);
GO


CREATE INDEX [IX_T_OrderDraft_ScopeOfficeId] ON [dbo].[T_OrderDraft] ([ScopeOfficeId]);
GO


CREATE INDEX [IX_T_OrderOperationHistory_OfficeId_RecordedAt] ON [T_OrderOperationHistory] ([OfficeId], [RecordedAt]);
GO


CREATE INDEX [IX_T_OrderOperationHistory_OrderId] ON [T_OrderOperationHistory] ([OrderId]);
GO


CREATE INDEX [IX_T_Sale_ClID] ON [T_Sale] ([ClID]);
GO


CREATE INDEX [IX_T_Sale_EmID] ON [T_Sale] ([EmID]);
GO


CREATE INDEX [IX_T_Sale_OrID] ON [T_Sale] ([OrID]);
GO


CREATE INDEX [IX_T_Sale_SoID] ON [T_Sale] ([SoID]);
GO


CREATE INDEX [IX_T_SaleDetail_PrID] ON [T_SaleDetail] ([PrID]);
GO


CREATE INDEX [IX_T_SaleDetail_SaID] ON [T_SaleDetail] ([SaID]);
GO


CREATE INDEX [IX_T_Shipment_ClID] ON [T_Shipment] ([ClID]);
GO


CREATE INDEX [IX_T_Shipment_EmID] ON [T_Shipment] ([EmID]);
GO


CREATE INDEX [IX_T_Shipment_OrID] ON [T_Shipment] ([OrID]);
GO


CREATE INDEX [IX_T_Shipment_SoID] ON [T_Shipment] ([SoID]);
GO


CREATE INDEX [IX_T_ShipmentDetail_PrID] ON [T_ShipmentDetail] ([PrID]);
GO


CREATE INDEX [IX_T_ShipmentDetail_ShID] ON [T_ShipmentDetail] ([ShID]);
GO


CREATE INDEX [IX_T_Stock_PrID] ON [T_Stock] ([PrID]);
GO


CREATE INDEX [IX_T_Syukko_ClID] ON [T_Syukko] ([ClID]);
GO


CREATE INDEX [IX_T_Syukko_EmID] ON [T_Syukko] ([EmID]);
GO


CREATE INDEX [IX_T_Syukko_OrID] ON [T_Syukko] ([OrID]);
GO


CREATE INDEX [IX_T_Syukko_SoID] ON [T_Syukko] ([SoID]);
GO


CREATE INDEX [IX_T_SyukkoDetail_PrID] ON [T_SyukkoDetail] ([PrID]);
GO


CREATE INDEX [IX_T_SyukkoDetail_SyID] ON [T_SyukkoDetail] ([SyID]);
GO


CREATE INDEX [IX_T_Warehousing_EmID] ON [T_Warehousing] ([EmID]);
GO


CREATE INDEX [IX_T_Warehousing_HaID] ON [T_Warehousing] ([HaID]);
GO


CREATE INDEX [IX_T_WarehousingDetail_PrID] ON [T_WarehousingDetail] ([PrID]);
GO


CREATE INDEX [IX_T_WarehousingDetail_WaID] ON [T_WarehousingDetail] ([WaID]);
GO


