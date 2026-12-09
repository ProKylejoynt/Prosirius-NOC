#Requires -Version 5.1
<#
.SYNOPSIS
    Creates (or re-keys) the PostgreSQL login and databases for Prosirius NOC and writes the protected secrets.json.

.DESCRIPTION
    - Connects to the local PostgreSQL server as a superuser. psql prompts YOU for that password; this script never
      sees, stores or logs it.
    - Generates a random 40-character password for the application login (default noc_app). The password is passed to
      psql through a process-local environment variable (read with \getenv) and written ONLY to
      <DataPath>\config\secrets.json. It is never printed, logged or placed on a command line.
    - Creates the application database (default noc) and, optionally, a separate throw-away benchmark database owned
      by the same login (ADR 0004 benchmark). PUBLIC loses CONNECT on both.
    - Restricts <DataPath>\config to SYSTEM and Administrators (full) and, if the service exists, NT SERVICE\<ServiceName>
      (read).

    Re-running rotates the application password and rewrites secrets.json. Restart the service afterwards.
    Requires an elevated PowerShell session and psql 15 or later.

.EXAMPLE
    .\New-NocDatabase.ps1 -BenchmarkDatabase noc_bench
#>
[CmdletBinding()]
param(
    [string] $PsqlPath = 'C:\Program Files\PostgreSQL\17\bin\psql.exe',
    [string] $HostName = 'localhost',
    [int] $Port = 5432,
    [string] $SuperUser = 'postgres',
    [ValidatePattern('^[a-z_][a-z0-9_]{1,62}$')] [string] $AppRole = 'noc_app',
    [ValidatePattern('^[a-z_][a-z0-9_]{1,62}$')] [string] $Database = 'noc',
    [ValidatePattern('^[a-z_][a-z0-9_]{1,62}$')] [string] $BenchmarkDatabase,
    [string] $DataPath = (Join-Path $env:ProgramData 'Prosirius\NOC'),
    [string] $ServiceName = 'ProsiriusNoc'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated PowerShell session.'
}
if (-not (Test-Path -LiteralPath $PsqlPath)) { throw "psql not found at $PsqlPath (use -PsqlPath)." }

# 40 characters from an unambiguous alphabet, generated with a cryptographic RNG.
$alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'.ToCharArray()
$bytes = New-Object byte[] 40
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$appPassword = -join ($bytes | ForEach-Object { $alphabet[$_ % $alphabet.Length] })

$databases = @($Database)
if ($BenchmarkDatabase) { $databases += $BenchmarkDatabase }

$sql = @"
\set ON_ERROR_STOP on
\getenv app_pw NOC_PROVISION_APP_PASSWORD
SELECT format('CREATE ROLE %I LOGIN', '$AppRole') WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '$AppRole') \gexec
ALTER ROLE $AppRole WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD :'app_pw';
"@
foreach ($db in $databases) {
    $sql += @"

SELECT format('CREATE DATABASE %I OWNER %I ENCODING ''UTF8''', '$db', '$AppRole') WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = '$db') \gexec
ALTER DATABASE $db OWNER TO $AppRole;
REVOKE CONNECT ON DATABASE $db FROM PUBLIC;
GRANT CONNECT ON DATABASE $db TO $AppRole;
"@
}

$workDir = Join-Path $env:TEMP ("noc-provision-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $workDir | Out-Null
& icacls.exe $workDir /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
$sqlFile = Join-Path $workDir 'provision.sql'
Set-Content -LiteralPath $sqlFile -Value $sql -Encoding ASCII

try {
    $env:NOC_PROVISION_APP_PASSWORD = $appPassword
    Write-Host "Connecting to PostgreSQL at ${HostName}:$Port as '$SuperUser'. Enter that account's password when psql asks." -ForegroundColor Cyan
    & $PsqlPath -h $HostName -p $Port -U $SuperUser -d postgres -X -q -f $sqlFile
    if ($LASTEXITCODE -ne 0) { throw "psql failed with exit code $LASTEXITCODE. Nothing was written to secrets.json." }
}
finally {
    Remove-Item Env:\NOC_PROVISION_APP_PASSWORD -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
}

# Protected secrets file (ADR 0006). Merge with any existing content (for example an Entra client secret).
$configDir = Join-Path $DataPath 'config'
New-Item -ItemType Directory -Force -Path $configDir | Out-Null
$grants = @('*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F')
if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) { $grants += "NT SERVICE\${ServiceName}:(OI)(CI)R" }
# No /T: on a file the (OI)(CI) grants do not apply, so stripping its inheritance would leave an empty DACL.
& icacls.exe $configDir /inheritance:r /grant:r @grants /Q | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Could not set ACLs on $configDir." }
if (Get-ChildItem -LiteralPath $configDir -Force) {
    & icacls.exe (Join-Path $configDir '*') /reset /T /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not reset ACLs on the files in $configDir." }
}

$secretsPath = Join-Path $configDir 'secrets.json'
$secrets = [ordered]@{}
if (Test-Path -LiteralPath $secretsPath) {
    $existing = Get-Content -LiteralPath $secretsPath -Raw | ConvertFrom-Json
    foreach ($p in $existing.PSObject.Properties) { $secrets[$p.Name] = $p.Value }
}
$secrets['ConnectionStrings'] = [ordered]@{
    Noc = "Host=$HostName;Port=$Port;Database=$Database;Username=$AppRole;Password=$appPassword"
}
if ($BenchmarkDatabase) {
    # Used only by the benchmark tooling (ADR 0004); the application reads ConnectionStrings:Noc.
    $secrets['ConnectionStrings']['NocBenchmark'] = "Host=$HostName;Port=$Port;Database=$BenchmarkDatabase;Username=$AppRole;Password=$appPassword"
}
[IO.File]::WriteAllText($secretsPath, ($secrets | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))
$appPassword = $null

Write-Host "Login '$AppRole' and database(s) $($databases -join ', ') are ready." -ForegroundColor Green
Write-Host "Connection string written to $secretsPath (access: SYSTEM, Administrators$(if ($grants.Count -gt 2) { ", NT SERVICE\$ServiceName (read)" }))."
Write-Host 'The application password was not displayed. Re-run this script to rotate it.'
