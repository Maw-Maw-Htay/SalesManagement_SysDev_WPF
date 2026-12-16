-- Apply only to the approved SalesManagement database after confirming the target connection.
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.T_Hattyu', N'U') IS NULL
    THROW 51000, N'The target database does not contain dbo.T_Hattyu.', 1;

IF COL_LENGTH(N'dbo.T_Hattyu', N'HaRequestedReceiptDate') IS NULL
    ALTER TABLE dbo.T_Hattyu ADD HaRequestedReceiptDate date NULL;
