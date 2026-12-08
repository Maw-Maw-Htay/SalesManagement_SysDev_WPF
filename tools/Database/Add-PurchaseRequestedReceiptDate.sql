-- Run on the approved SalesManagement database only.
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.T_Hattyu', N'U') IS NULL
    THROW 51000, N'対象のデータベースに発注テーブルがありません。', 1;

IF COL_LENGTH(N'dbo.T_Hattyu', N'HaRequestedReceiptDate') IS NULL
    ALTER TABLE dbo.T_Hattyu ADD HaRequestedReceiptDate date NULL;
