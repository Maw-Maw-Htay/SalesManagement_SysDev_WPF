$ErrorActionPreference = 'Stop'
$server = '(localdb)\MSSQLLocalDB'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$migration = Join-Path $root 'SalesManagement_SysDev/Data/Database/PrepareStockMovementHistory.sql'
function Invoke-VerificationSql {
    param([string]$Database, [string]$Query, [string]$File, [int]$Version)
    $arguments = @('-S', $server, '-E', '-C', '-I', '-b', '-d', $Database, '-f', '65001')
    if ($Query) { $arguments += @('-Q', $Query) }
    if ($File) { $arguments += @('-v', "Version=$Version", '-i', $File) }
    & sqlcmd @arguments
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed ($LASTEXITCODE): $Database $File" }
}
foreach ($version in @(29, 30)) {
    $database = 'StockHistoryVerify_' + [guid]::NewGuid().ToString('N')
    $created = $false
    try {
        Invoke-VerificationSql -Database master -Query "CREATE DATABASE [$database]"
        $created = $true
        Invoke-VerificationSql -Database $database -File (Join-Path $PSScriptRoot 'setup.sql') -Version $version
        Invoke-VerificationSql -Database $database -File (Join-Path $PSScriptRoot "fixtures/pr$version.sql") -Version $version
        Invoke-VerificationSql -Database $database -File (Join-Path $PSScriptRoot 'legacy.sql') -Version $version
        foreach ($run in @(1, 2)) {
            Invoke-VerificationSql -Database $database -File $migration -Version $version
            Invoke-VerificationSql -Database $database -File (Join-Path $PSScriptRoot 'assert.sql') -Version $version
            Write-Output "PR $version migration $run verified"
        }
        if ($version -eq 30) {
            $previousConnection = $env:SALESMANAGEMENT_CONNECTION_STRING
            try {
                $env:SALESMANAGEMENT_CONNECTION_STRING = "Data Source=$server;Initial Catalog=$database;Integrated Security=True;TrustServerCertificate=True"
                & dotnet run --project (Join-Path $PSScriptRoot 'StockMovementHistoryChecks.csproj') -p:UseAppHost=false
                if ($LASTEXITCODE -ne 0) { throw "BusinessHistoryService verification failed" }
            }
            finally { $env:SALESMANAGEMENT_CONNECTION_STRING = $previousConnection }
        }
        Invoke-VerificationSql -Database $database -File (Join-Path $PSScriptRoot 'new-writes.sql') -Version $version
        Write-Output "PR $version new-write constraints verified"
    }
    finally {
        if ($created -and $database -match '^StockHistoryVerify_[0-9a-f]{32}$') {
            Invoke-VerificationSql -Database master -Query "DROP DATABASE [$database]"
        }
    }
}
