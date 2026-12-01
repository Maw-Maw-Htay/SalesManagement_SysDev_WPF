[CmdletBinding()]
param(
    [string]$RepositoryPath,
    [ValidatePattern('^SalesManagement_TeamTest_[0-9]{8}_[0-9]{9}_[a-f0-9]{8}$')]
    [string]$DatabaseName,
    [switch]$PrepareOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-AppProject {
    $relativeProject = 'SalesManagement_SysDev\SalesManagement_SysDev.csproj'
    if (-not $RepositoryPath) {
        foreach ($candidate in @($PSScriptRoot, (Split-Path -Parent $PSScriptRoot), (Get-Location).Path)) {
            $project = Join-Path $candidate $relativeProject
            if (Test-Path -LiteralPath $project -PathType Leaf) {
                return (Resolve-Path -LiteralPath $project).Path
            }
        }
        $repoPath = (Read-Host 'Path to the GitHub Desktop repository folder').Trim().Trim('"')
    }
    else { $repoPath = $RepositoryPath }
    if ([string]::IsNullOrWhiteSpace($repoPath)) { throw 'A repository folder is required.' }
    $project = Join-Path $repoPath $relativeProject
    if (-not (Test-Path -LiteralPath $project -PathType Leaf)) {
        throw ('The WPF project was not found in: ' + $repoPath)
    }
    return (Resolve-Path -LiteralPath $project).Path
}

function New-ConnectionString([string]$catalog) {
    $builder = [System.Data.SqlClient.SqlConnectionStringBuilder]::new()
    $builder['Data Source'] = '(LocalDB)\MSSQLLocalDB'
    $builder['Initial Catalog'] = $catalog
    $builder['Integrated Security'] = $true
    $builder['Connect Timeout'] = 15
    return $builder.ToString()
}

function Invoke-SqlBatch($connection, [string]$sql, [string]$password = '') {
    $command = $connection.CreateCommand()
    try {
        $command.CommandText = $sql
        $command.CommandTimeout = 60
        if ($password) {
            $parameter = $command.Parameters.Add('@TestPassword', [System.Data.SqlDbType]::NVarChar, 10)
            $parameter.Value = $password
        }
        $null = $command.ExecuteNonQuery()
    }
    finally { $command.Dispose() }
}

function Get-SqlValue($connection, [string]$sql) {
    $command = $connection.CreateCommand()
    try {
        $command.CommandText = $sql
        return $command.ExecuteScalar()
    }
    finally { $command.Dispose() }
}

if (-not $PrepareOnly) {
    $appProject = Get-AppProject
    $dotnet = (Get-Command dotnet -CommandType Application).Source
}

$marker = 'SalesManagementTeamTest/1'
$createNew = -not $DatabaseName
if ($createNew) {
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd_HHmmssfff', [Globalization.CultureInfo]::InvariantCulture)
    $random = [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $DatabaseName = "SalesManagement_TeamTest_${stamp}_${random}"
    $schema = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Schema.sql'), [Text.Encoding]::UTF8)
    $history = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'StockHideHistory.sql'), [Text.Encoding]::UTF8)
    $seed = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Seed.sql'), [Text.Encoding]::UTF8)
}

$master = New-Object System.Data.SqlClient.SqlConnection (New-ConnectionString 'master')
try {
    $master.Open()
    if ((Get-SqlValue $master "SELECT CONVERT(int, SERVERPROPERTY('IsLocalDB'));") -ne 1) {
        throw 'The connected SQL Server is not LocalDB.'
    }

    if ($createNew) {
        $securePassword = Read-Host -AsSecureString 'Shared test password from the test specification (T01)'
        $buffer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
        try { $password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($buffer) }
        finally {
            [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($buffer)
            $securePassword.Dispose()
        }
        if ($password -cnotmatch '^[0-9A-Za-z]{4,10}$') {
            throw 'Use a test password with 4 to 10 ASCII letters or digits.'
        }
        Invoke-SqlBatch $master "CREATE DATABASE [$DatabaseName] COLLATE SQL_Latin1_General_CP1_CI_AS;"
        Write-Host "Created $DatabaseName."
    }
}
finally { $master.Dispose() }

$connectionString = New-ConnectionString $DatabaseName
$fixture = New-Object System.Data.SqlClient.SqlConnection $connectionString
try {
    $fixture.Open()
    if ($fixture.Database -ne $DatabaseName) { throw 'Unexpected database name.' }

    if ($createNew) {
        foreach ($batch in [regex]::Split($schema, '(?im)^\s*GO[ \t]*\r?$')) {
            if (-not [string]::IsNullOrWhiteSpace($batch)) { Invoke-SqlBatch $fixture $batch }
        }
        Invoke-SqlBatch $fixture $history
        Invoke-SqlBatch $fixture $seed $password
    }

    $actualMarker = Get-SqlValue $fixture @'
SELECT CONVERT(nvarchar(100), value)
FROM sys.extended_properties
WHERE class = 0 AND name = N'SalesManagementTeamTestFixture';
'@
    if ($actualMarker -cne $marker) { throw 'The database does not contain the expected team test fixture marker.' }
}
finally {
    $fixture.Dispose()
    if ($createNew) { $password = $null }
}

Write-Host "Test database: $DatabaseName"
if ($createNew) { Write-Host 'Baseline: 4 employees, 1 maker, 3 products (2 active), 3 customers (2 active).' }
if ($PrepareOnly) { return }

$previousConnection = [Environment]::GetEnvironmentVariable('SALESMANAGEMENT_CONNECTION_STRING', 'Process')
try {
    [Environment]::SetEnvironmentVariable('SALESMANAGEMENT_CONNECTION_STRING', $connectionString, 'Process')
    & $dotnet run --project $appProject --no-launch-profile
    if ($LASTEXITCODE -ne 0) { throw "The WPF application exited with code $LASTEXITCODE." }
}
finally {
    [Environment]::SetEnvironmentVariable('SALESMANAGEMENT_CONNECTION_STRING', $previousConnection, 'Process')
}
