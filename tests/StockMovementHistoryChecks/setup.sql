CREATE TABLE dbo.M_Product (PrID int NOT NULL PRIMARY KEY);
CREATE TABLE dbo.T_Stock (StID int NOT NULL PRIMARY KEY);
CREATE TABLE dbo.M_SalesOffice (SoID int NOT NULL PRIMARY KEY);
CREATE TABLE dbo.T_Chumon (ChID int NOT NULL PRIMARY KEY, SoID int NOT NULL);
CREATE TABLE dbo.T_Hattyu (HaID int NOT NULL PRIMARY KEY, RegisteredOfficeId int NULL);
CREATE TABLE dbo.T_Warehousing (WaID int NOT NULL PRIMARY KEY, HaID int NOT NULL);
CREATE TABLE dbo.M_Position (PoID int NOT NULL PRIMARY KEY, PoName nvarchar(50) NOT NULL, PoFlag int NOT NULL, PoHidden nvarchar(100) NULL);
CREATE TABLE dbo.M_Employee (
    EmID int NOT NULL PRIMARY KEY, EmName nvarchar(50) NOT NULL, SoID int NOT NULL, PoID int NOT NULL,
    EmHiredate date NOT NULL, EmPassword nvarchar(10) NOT NULL, EmPasswordHash nvarchar(255) NULL,
    EmPhone nvarchar(13) NOT NULL, EmFlag int NOT NULL, EmHidden nvarchar(100) NULL);
INSERT dbo.M_Product VALUES (1),(2),(3);
INSERT dbo.M_SalesOffice VALUES (1),(2);
INSERT dbo.M_Position VALUES (1,N'管理者',0,NULL),(2,N'物流',0,NULL);
INSERT dbo.M_Employee VALUES
    (10,N'東京管理者',1,1,'20200101',N'x',NULL,N'',0,NULL),
    (11,N'東京物流',1,2,'20200101',N'x',NULL,N'',0,NULL),
    (12,N'大阪物流',2,2,'20200101',N'x',NULL,N'',0,NULL);
INSERT dbo.T_Chumon VALUES (101,2);
INSERT dbo.T_Hattyu VALUES (301,2),(302,NULL);
INSERT dbo.T_Warehousing VALUES (201,301),(202,302);
