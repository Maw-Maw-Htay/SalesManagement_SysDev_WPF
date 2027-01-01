[CmdletBinding()]
param(
    [switch]$Apply,
    [switch]$DevelopmentSampleData,
    [string]$Database = 'SalesManagement'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($Database -ne 'SalesManagement' -and $Database -notmatch '^SalesManagement_InventorySampleChecks_[a-f0-9]{32}$') {
    throw 'Only the local development database or a dedicated inventory test copy is supported.'
}
if ($Apply -and -not $DevelopmentSampleData) {
    throw 'Apply requires -DevelopmentSampleData to explicitly identify the DEV26 sample fixture.'
}
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$script = Join-Path $PSScriptRoot 'Seed-DEV26Inventory.sql'
$backupPath = ''
# Run all identity and transaction checks before creating a backup or changing rows.
& sqlcmd -S '(LocalDB)\MSSQLLocalDB' -d $Database -E -C -b -f 65001 -W -i $script -v 'Apply=0' 'BackupPath=not-applicable'
if ($LASTEXITCODE -ne 0) { throw 'Preview failed. No correction was applied.' }
if (-not $Apply) { return }

# Reuse the existing private-directory protection; never place backups in source control.
& (Join-Path $root 'tools/DemoDatabase/Protect-PrivateDirectory.ps1')
$directory = Join-Path $root 'build_verify/demo-database/private/backups'
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$backupPath = Join-Path $directory "$Database-inventory-$stamp.bak"
if (Test-Path -LiteralPath $backupPath) { throw 'Backup already exists; refusing to overwrite it.' }
$sqlPath = $backupPath.Replace("'", "''")
$backupSql = @"
IF SERVERPROPERTY('IsLocalDB') <> 1 THROW 51000, N'LocalDB only.', 1;
BACKUP DATABASE [$Database] TO DISK=N'$sqlPath' WITH COPY_ONLY,CHECKSUM,NOFORMAT,NOINIT;
RESTORE VERIFYONLY FROM DISK=N'$sqlPath' WITH CHECKSUM;
"@
& sqlcmd -S '(LocalDB)\MSSQLLocalDB' -d $Database -E -C -b -Q $backupSql
if ($LASTEXITCODE -ne 0) { throw 'Backup or checksum verification failed. No correction was applied.' }
$evidence = [ordered]@{
    Database = $Database; Path = $backupPath; CreatedUtc = $stamp
    SHA256 = (Get-FileHash -LiteralPath $backupPath -Algorithm SHA256).Hash
    Bytes = (Get-Item -LiteralPath $backupPath).Length
    CopyOnly = $true; VerifiedBy = 'RESTORE VERIFYONLY WITH CHECKSUM'
}
$evidence | ConvertTo-Json | Set-Content -LiteralPath ($backupPath + '.json') -Encoding UTF8
Write-Output ('Verified backup: ' + $backupPath)
& sqlcmd -S '(LocalDB)\MSSQLLocalDB' -d $Database -E -C -b -f 65001 -W -i $script -v 'Apply=1' ('BackupPath="' + $sqlPath + '"')
if ($LASTEXITCODE -ne 0) { throw 'Correction failed. The transaction was rolled back; the backup is retained.' }
