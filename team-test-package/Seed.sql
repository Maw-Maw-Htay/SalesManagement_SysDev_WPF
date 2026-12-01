SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() NOT LIKE N'SalesManagement[_]TeamTest[_]%'
    OR CONVERT(int, SERVERPROPERTY('IsLocalDB')) <> 1
    THROW 51000, N'Invalid team test database.', 1;

BEGIN TRANSACTION;

SET IDENTITY_INSERT dbo.M_SalesOffice ON;
INSERT dbo.M_SalesOffice (SoID, SoName, SoAddress, SoPhone, SoPostal, SoFAX, SoFlag)
VALUES
    (1, N'試験営業所X', N'東京都試験区1', N'0312345678', N'1234567', N'0312345679', 0),
    (2, N'試験営業所Y', N'東京都試験区2', N'0312345678', N'1234567', N'0312345679', 0);
SET IDENTITY_INSERT dbo.M_SalesOffice OFF;

SET IDENTITY_INSERT dbo.M_Position ON;
INSERT dbo.M_Position (PoID, PoName, PoFlag)
VALUES (1, N'管理者', 0), (2, N'物流', 0), (3, N'営業', 0);
SET IDENTITY_INSERT dbo.M_Position OFF;

INSERT dbo.M_Employee (EmID, EmName, SoID, PoID, EmHiredate, EmPassword, EmPhone, EmFlag)
VALUES
    (900001, N'試験管理者',   1, 1, '20261101', @TestPassword, N'0312345678', 0),
    (900002, N'試験物流担当', 1, 2, '20261101', @TestPassword, N'0312345678', 0),
    (900003, N'試験営業担当X', 1, 3, '20261101', @TestPassword, N'0312345678', 0),
    (900004, N'試験営業担当Y', 2, 3, '20261101', @TestPassword, N'0312345678', 0);

SET IDENTITY_INSERT dbo.M_Maker ON;
INSERT dbo.M_Maker (MaID, MaName, MaAddress, MaPhone, MaPostal, MaFAX, MaFlag)
VALUES (1, N'試験メーカーF', N'東京都試験区1', N'0312345678', N'1234567', N'0312345679', 0);
SET IDENTITY_INSERT dbo.M_Maker OFF;

SET IDENTITY_INSERT dbo.M_MajorClassification ON;
INSERT dbo.M_MajorClassification (McID, McName, McFlag) VALUES (1, N'試験大分類', 0);
SET IDENTITY_INSERT dbo.M_MajorClassification OFF;

SET IDENTITY_INSERT dbo.M_SmallClassification ON;
INSERT dbo.M_SmallClassification (ScID, McID, ScName, ScFlag) VALUES (1, 1, N'試験小分類K', 0);
SET IDENTITY_INSERT dbo.M_SmallClassification OFF;

SET IDENTITY_INSERT dbo.M_Client ON;
INSERT dbo.M_Client (ClID, SoID, ClName, ClAddress, ClPhone, ClPostal, ClFAX, ClFlag, ClHidden)
VALUES
    (1, 1, N'試験顧客A', N'東京都試験区1', N'0312345678', N'1234567', N'0312345679', 0, NULL),
    (2, 2, N'試験顧客B', N'東京都試験区1', N'0312345678', N'1234567', N'0312345679', 0, NULL),
    (3, 1, N'試験顧客C', N'東京都試験区1', N'0312345678', N'1234567', N'0312345679', 2, N'共通テスト用');
SET IDENTITY_INSERT dbo.M_Client OFF;

SET IDENTITY_INSERT dbo.M_Product ON;
INSERT dbo.M_Product (PrID, MaID, PrName, Price, PrJCode, PrSafetyStock, ScID, PrModelNumber, PrColor, PrReleaseDate, PrFlag, PrHidden)
VALUES
    (1, 1, N'試験商品A', 1000, N'4900000000019', 1, 1, N'MODEL-A', N'WHITE', '20261101', 0, NULL),
    (2, 1, N'試験商品B', 2000, N'4900000000026', 1, 1, N'MODEL-B', N'WHITE', '20261101', 0, NULL),
    (3, 1, N'試験商品C', 3000, N'4900000000033', 1, 1, N'MODEL-C', N'WHITE', '20261101', 2, N'共通テスト用');
SET IDENTITY_INSERT dbo.M_Product OFF;

INSERT dbo.T_Stock (PrID, StQuantity, StFlag) VALUES (1, 10, 0), (2, 20, 0), (3, 0, 0);

CREATE TABLE dbo.T_OutboundOfficeScope
(
    WarehouseOfficeId int NOT NULL REFERENCES dbo.M_SalesOffice(SoID),
    DestinationOfficeId int NOT NULL REFERENCES dbo.M_SalesOffice(SoID),
    PRIMARY KEY (WarehouseOfficeId, DestinationOfficeId)
);

INSERT dbo.T_OutboundOfficeScope (WarehouseOfficeId, DestinationOfficeId) VALUES (1, 1);

IF (SELECT COUNT(*) FROM dbo.M_Employee) <> 4
    OR (SELECT COUNT(*) FROM dbo.M_Maker) <> 1
    OR (SELECT COUNT(*) FROM dbo.M_Product) <> 3
    OR (SELECT COUNT(*) FROM dbo.M_Product WHERE PrFlag = 0) <> 2
    OR (SELECT COUNT(*) FROM dbo.M_Client) <> 3
    OR (SELECT COUNT(*) FROM dbo.M_Client WHERE ClFlag = 0) <> 2
    OR NOT EXISTS (SELECT 1 FROM dbo.T_Stock WHERE PrID = 1 AND StQuantity = 10 AND StFlag = 0)
    OR NOT EXISTS (SELECT 1 FROM dbo.T_Stock WHERE PrID = 2 AND StQuantity = 20 AND StFlag = 0)
    THROW 51001, N'Team test baseline verification failed.', 1;

EXEC sys.sp_addextendedproperty
    @name = N'SalesManagementTeamTestFixture', @value = N'SalesManagementTeamTest/1';

COMMIT TRANSACTION;
