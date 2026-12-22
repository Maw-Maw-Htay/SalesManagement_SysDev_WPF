-- Read-only compatibility contract for the approved T_OperationHistory schema.
-- Result: 0 = ready, 1 = schema missing or incompatible, 2 = read/write permission missing.
DECLARE @auditTable int = OBJECT_ID(N'dbo.T_OperationHistory', N'U');

IF @auditTable IS NULL
BEGIN
    SELECT 1 AS [Value];
    RETURN;
END;

IF ISNULL(HAS_PERMS_BY_NAME(N'dbo.T_OperationHistory', N'OBJECT', N'SELECT'), 0) <> 1
    OR ISNULL(HAS_PERMS_BY_NAME(N'dbo.T_OperationHistory', N'OBJECT', N'INSERT'), 0) <> 1
BEGIN
    SELECT 2 AS [Value];
    RETURN;
END;

IF NOT EXISTS (
    SELECT 1 FROM sys.extended_properties
    WHERE class = 1 AND major_id = @auditTable AND minor_id = 0
      AND name = N'OperationHistorySchemaVersion' AND TRY_CONVERT(int, value) = 1
)
OR EXISTS (
    -- String lengths are expressed in bytes, as in sys.columns.
    SELECT name, data_type, byte_length, scale, nullable, identity_column
    FROM (VALUES
        (N'Id', N'bigint', 8, 0, 0, 1),
        (N'CommandId', N'uniqueidentifier', 16, 0, 0, 0),
        (N'IsCommandRoot', N'bit', 1, 0, 0, 0),
        (N'RecordedAt', N'datetimeoffset', 10, 7, 0, 0),
        (N'ModuleCode', N'varchar', 24, 0, 0, 0),
        (N'TargetType', N'varchar', 24, 0, 0, 0),
        (N'TargetKey', N'varchar', 64, 0, 0, 0),
        (N'TargetNumber', N'nvarchar', 128, 0, 0, 0),
        (N'TargetName', N'nvarchar', 400, 0, 1, 0),
        (N'OperationCode', N'varchar', 32, 0, 0, 0),
        (N'ActorEmployeeId', N'int', 4, 0, 0, 0),
        (N'ActorName', N'nvarchar', 200, 0, 0, 0),
        (N'ActorOfficeId', N'int', 4, 0, 0, 0),
        (N'ActorOfficeName', N'nvarchar', 200, 0, 0, 0),
        (N'ScopeOfficeId', N'int', 4, 0, 1, 0),
        (N'ApproverEmployeeId', N'int', 4, 0, 1, 0),
        (N'ApprovedAt', N'datetimeoffset', 10, 7, 1, 0),
        (N'Reason', N'nvarchar', -1, 0, 1, 0),
        (N'PayloadVersion', N'smallint', 2, 0, 0, 0),
        (N'BeforeJson', N'nvarchar', -1, 0, 1, 0),
        (N'AfterJson', N'nvarchar', -1, 0, 1, 0),
        (N'LegacySource', N'varchar', 24, 0, 1, 0),
        (N'LegacyEventId', N'bigint', 8, 0, 1, 0)
    ) AS expected(name, data_type, byte_length, scale, nullable, identity_column)
    EXCEPT
    SELECT name, TYPE_NAME(system_type_id), max_length, scale, is_nullable, is_identity
    FROM sys.columns WHERE object_id = @auditTable AND is_computed = 0
)
OR EXISTS (
    SELECT expected.name, expected.column_name
    FROM (VALUES
        (N'DF_OperationHistory_RecordedAt', N'RecordedAt'),
        (N'DF_OperationHistory_PayloadVersion', N'PayloadVersion')
    ) AS expected(name, column_name)
    EXCEPT
    SELECT dc.name, col.name
    FROM sys.default_constraints dc
    JOIN sys.columns col ON col.object_id = dc.parent_object_id AND col.column_id = dc.parent_column_id
    WHERE dc.parent_object_id = @auditTable
)
OR EXISTS (
    SELECT name
    FROM (VALUES
        (N'CK_OperationHistory_Module'), (N'CK_OperationHistory_Operation'),
        (N'CK_OperationHistory_Ids'), (N'CK_OperationHistory_Payload'),
        (N'CK_OperationHistory_Legacy'), (N'CK_OperationHistory_Approval')
    ) AS expected(name)
    EXCEPT
    SELECT name FROM sys.check_constraints
    WHERE parent_object_id = @auditTable AND is_disabled = 0 AND is_not_trusted = 0
)
OR EXISTS (
    SELECT name, unique_index, primary_key, filtered, key_columns
    FROM (VALUES
        (N'PK_OperationHistory', 1, 1, 0, N'Id'),
        (N'UX_OperationHistory_CommandEvent', 1, 0, 0, N'CommandId,ModuleCode,TargetType,TargetKey,OperationCode'),
        (N'UX_OperationHistory_CommandRoot', 1, 0, 1, N'CommandId'),
        (N'UX_OperationHistory_LegacyEvent', 1, 0, 1, N'LegacySource,LegacyEventId'),
        (N'IX_OperationHistory_RecordedAt', 0, 0, 0, N'RecordedAt DESC,Id DESC'),
        (N'IX_OperationHistory_ModuleOfficeTime', 0, 0, 0, N'ModuleCode,ScopeOfficeId,RecordedAt DESC,Id DESC'),
        (N'IX_OperationHistory_TargetTime', 0, 0, 0, N'ModuleCode,TargetType,TargetKey,RecordedAt DESC,Id DESC')
    ) AS expected(name, unique_index, primary_key, filtered, key_columns)
    EXCEPT
    SELECT ix.name, ix.is_unique, ix.is_primary_key, ix.has_filter,
           STRING_AGG(col.name + CASE key_col.is_descending_key WHEN 1 THEN N' DESC' ELSE N'' END, N',')
                      WITHIN GROUP (ORDER BY key_col.key_ordinal)
    FROM sys.indexes ix
    JOIN sys.index_columns key_col ON key_col.object_id = ix.object_id AND key_col.index_id = ix.index_id
    JOIN sys.columns col ON col.object_id = key_col.object_id AND col.column_id = key_col.column_id
    WHERE ix.object_id = @auditTable AND ix.is_disabled = 0 AND ix.is_hypothetical = 0 AND key_col.key_ordinal > 0
    GROUP BY ix.name, ix.is_unique, ix.is_primary_key, ix.has_filter
)
BEGIN
    SELECT 1 AS [Value];
    RETURN;
END;

SELECT 0 AS [Value];
