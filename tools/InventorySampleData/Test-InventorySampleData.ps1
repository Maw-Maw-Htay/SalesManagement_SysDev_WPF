[CmdletBinding()]
param([Parameter(Mandatory)][string]$SourceBackup)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$database = 'SalesManagement_InventorySampleChecks_' + [Guid]::NewGuid().ToString('N')
$directory = Join-Path $root "build_verify/demo-database/private/$database"
& (Join-Path $root 'tools/DemoDatabase/Protect-PrivateDirectory.ps1')
New-Item -ItemType Directory -Path $directory | Out-Null
function Query([string]$sql) {
    $result = & sqlcmd -S '(LocalDB)\MSSQLLocalDB' -d $database -E -C -b -W -h -1 -Q $sql
    if ($LASTEXITCODE -ne 0) { throw 'Isolated test query failed.' }
    return ($result -join "`n").Trim()
}
function Check([bool]$condition, [string]$message) {
    if (-not $condition) { throw "FAIL $message" }
    Write-Output "PASS $message"
}
$source = (Resolve-Path -LiteralPath $SourceBackup).Path.Replace("'", "''")
$mdf = (Join-Path $directory 'data.mdf').Replace("'", "''")
$ldf = (Join-Path $directory 'log.ldf').Replace("'", "''")
$restore = @"
IF DB_ID(N'$database') IS NOT NULL THROW 51000,N'Test name already exists.',1;
RESTORE VERIFYONLY FROM DISK=N'$source' WITH CHECKSUM;
RESTORE DATABASE [$database] FROM DISK=N'$source'
WITH MOVE N'SalesManagement' TO N'$mdf',MOVE N'SalesManagement_log' TO N'$ldf',CHECKSUM,RECOVERY;
"@
& sqlcmd -S '(LocalDB)\MSSQLLocalDB' -d master -E -C -b -Q $restore
if ($LASTEXITCODE -ne 0) { throw 'Isolated restore failed.' }
Write-Output "Isolated database: $database"
$stockBefore = Query 'SET NOCOUNT ON; SELECT StID,PrID,StQuantity,StFlag FROM dbo.T_Stock ORDER BY StID;'
$otherTables = @'
SET NOCOUNT ON;
DECLARE @sql nvarchar(max);
SELECT @sql=STRING_AGG(CONVERT(nvarchar(max),N'SELECT N'''+REPLACE(t.name,'''','''''')+N''' Name,COUNT_BIG(*) Rows,CHECKSUM_AGG(BINARY_CHECKSUM(*)) Fingerprint FROM '+QUOTENAME(s.name)+N'.'+QUOTENAME(t.name)),N' UNION ALL ')
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.is_ms_shipped=0 AND t.name<>N'T_Stock';
SET @sql=N'SELECT * FROM ('+@sql+N') x ORDER BY Name;'; EXEC sys.sp_executesql @sql;
'@
$otherBefore = Query $otherTables
$tool = Join-Path $PSScriptRoot 'Invoke-InventorySampleData.ps1'
$seed = Join-Path $PSScriptRoot 'Seed-DEV26Inventory.sql'
# Refuse direct apply without a backup, and prove the stock rows remain unchanged.
& sqlcmd -S '(LocalDB)\MSSQLLocalDB' -d $database -E -C -b -W -i $seed -v 'Apply=1' 'BackupPath=not-applicable'
Check ($LASTEXITCODE -ne 0) 'apply refuses an unverified backup'
Check ((Query 'SET NOCOUNT ON; SELECT StID,PrID,StQuantity,StFlag FROM dbo.T_Stock ORDER BY StID;') -eq $stockBefore) 'refused apply preserves all balances'
Query "UPDATE dbo.M_Product SET PrJcode=N'not-a-sample' WHERE PrModelNumber=N'DEV26-PC001';" | Out-Null
& sqlcmd -S '(LocalDB)\MSSQLLocalDB' -d $database -E -C -b -W -i $seed -v 'Apply=0' 'BackupPath=not-applicable'
Check ($LASTEXITCODE -ne 0) 'a mismatched sample identity aborts the entire correction'
Query "UPDATE dbo.M_Product SET PrJcode=N'4902602600014' WHERE PrModelNumber=N'DEV26-PC001';" | Out-Null
# The source fixture has a pending receipt for DEV26-PC022. A posted one must block seeding.
$receiptId = Query "SET NOCOUNT ON; SELECT TOP(1) d.WaID FROM dbo.T_WarehousingDetail d JOIN dbo.M_Product p ON p.PrID=d.PrID WHERE p.PrModelNumber=N'DEV26-PC022';"
Query "UPDATE dbo.T_Warehousing SET WaShelfFlag=1 WHERE WaID=$receiptId;" | Out-Null
& sqlcmd -S '(LocalDB)\MSSQLLocalDB' -d $database -E -C -b -W -i $seed -v 'Apply=0' 'BackupPath=not-applicable'
Check ($LASTEXITCODE -ne 0) 'a posted receipt blocks speculative opening balances'
Query "UPDATE dbo.T_Warehousing SET WaShelfFlag=0 WHERE WaID=$receiptId;" | Out-Null
& $tool -Database $database -Apply -DevelopmentSampleData
Check ((Query 'SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.T_Stock;') -eq '193') '28 missing balances are created in the isolated development copy'
$stockAfter = Query 'SET NOCOUNT ON; SELECT StID,PrID,StQuantity,StFlag FROM dbo.T_Stock ORDER BY StID;'
Check (@($stockBefore -split "`n" | Where-Object { ($_ -ne '') -and $_ -notin ($stockAfter -split "`n") }).Count -eq 0) 'all 165 preexisting stock rows retain every field'
Check ((Query $otherTables) -eq $otherBefore) 'all other tables retain counts and content fingerprints'
& $tool -Database $database -Apply -DevelopmentSampleData
Check ((Query 'SET NOCOUNT ON; SELECT StID,PrID,StQuantity,StFlag FROM dbo.T_Stock ORDER BY StID;') -eq $stockAfter) 'second run creates no rows and changes no stock values'
Check ((Query $otherTables) -eq $otherBefore) 'second run also preserves all transaction and master tables'
Write-Output 'PASS inventory sample correction checks. Isolated database retained for review.'
