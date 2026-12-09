#Requires -Version 5.1
<#
.SYNOPSIS
    Non-production, non-elevated smoke test of a published Prosirius NOC build (ADR 0009).

.DESCRIPTION
    Runs the published executable exactly as the service would (same binary, same start-up validation), but as a
    console process in the 'Testing' environment against a throw-away SQLite database and data folder on loopback HTTP.
    Nothing is installed and no production configuration or secrets are used.

    Checks:
      1. '--migrate' applies migrations and exits with code 0.
      2. The host starts and /health/live and /health/ready return 200.
      3. /api/auth/status reports the truthful 'NotConfigured' sign-in mode, and protected APIs return 401.
      4. The service run marker is written. After a forced kill (an unclean stop), the next start detects and logs
         the interruption. This is the mechanism Windows service recovery relies on.

    Also checks that the real Production environment refuses to start with this non-production configuration
    (SQLite + HTTP).

.EXAMPLE
    dotnet publish src\Prosirius.Noc.Web -c Release -o artifacts\publish
    .\deploy\windows\Test-NocConsoleSmoke.ps1 -PublishPath artifacts\publish
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $PublishPath,

    [int] $Port = 5095
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$exe = Join-Path (Resolve-Path -LiteralPath $PublishPath).Path 'Prosirius.Noc.Web.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Not found: $exe" }

$work = Join-Path ([IO.Path]::GetTempPath()) ("noc-smoke-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$baseUrl = "http://127.0.0.1:$Port"
$results = New-Object System.Collections.Generic.List[object]

function Set-SmokeEnvironment([string] $EnvironmentName) {
    $env:ASPNETCORE_ENVIRONMENT = $EnvironmentName
    $env:NOC_Hosting__DataDirectory = $work
    $env:NOC_Database__Provider = 'Sqlite'
    $env:NOC_ConnectionStrings__Noc = "Data Source=$(Join-Path $work 'smoke.db')"
    $env:NOC_Authentication__Mode = 'NotConfigured'
}

function Add-Result([string] $Check, [bool] $Passed, [string] $Detail = '') {
    $results.Add([pscustomobject]@{ Check = $Check; Result = $(if ($Passed) { 'Pass' } else { 'Fail' }); Detail = $Detail })
}

function Get-Status([string] $Path) {
    try {
        return (Invoke-WebRequest -Uri ($baseUrl + $Path) -UseBasicParsing -TimeoutSec 5).StatusCode
    }
    catch [System.Net.WebException] {
        if ($_.Exception.Response) { return [int]$_.Exception.Response.StatusCode }
        return 0
    }
}

function Start-Noc {
    $p = Start-Process -FilePath $exe -ArgumentList @('--urls', $baseUrl) -WorkingDirectory $work -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $work "stdout-$([Guid]::NewGuid().ToString('N')).log") -RedirectStandardError (Join-Path $work 'stderr.log')
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline) {
        if ($p.HasExited) { throw "The host exited early with code $($p.ExitCode). See $work." }
        if ((Get-Status '/health/ready') -eq 200) { return $p }
        Start-Sleep -Milliseconds 500
    }
    throw 'The host did not become ready within 60 seconds.'
}

try {
    # 1. Production must refuse the non-production configuration (SQLite and HTTP only).
    Set-SmokeEnvironment 'Production'
    $refused = Start-Process -FilePath $exe -ArgumentList @('--urls', $baseUrl) -WorkingDirectory $work -PassThru -Wait -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $work 'production-refusal.log') -RedirectStandardError (Join-Path $work 'production-refusal.err.log')
    $refusalText = (Get-Content (Join-Path $work 'production-refusal.log'), (Join-Path $work 'production-refusal.err.log') -Raw -ErrorAction SilentlyContinue) -join "`n"
    Add-Result 'Production refuses SQLite and HTTP-only configuration' ($refused.ExitCode -ne 0 -and $refusalText -match 'SQLite' -and $refusalText -match 'HTTPS') "exit code $($refused.ExitCode)"
    $startupErrors = Join-Path $work 'logs\startup-errors.log'
    Add-Result 'Refusal reasons written to logs\startup-errors.log for service operators' ((Test-Path -LiteralPath $startupErrors) -and ((Get-Content -LiteralPath $startupErrors -Raw) -match 'HTTPS'))

    # 2. Migrations through the documented command.
    Set-SmokeEnvironment 'Testing'
    $migrate = Start-Process -FilePath $exe -ArgumentList @('--migrate') -WorkingDirectory $work -PassThru -Wait -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $work 'migrate.log') -RedirectStandardError (Join-Path $work 'migrate.err.log')
    Add-Result "'--migrate' applies migrations and exits" ($migrate.ExitCode -eq 0) "exit code $($migrate.ExitCode)"

    # 3. Start, health and truthful state.
    $first = Start-Noc
    Add-Result '/health/live returns 200' ((Get-Status '/health/live') -eq 200)
    Add-Result '/health/ready returns 200' ((Get-Status '/health/ready') -eq 200)
    $status = Invoke-RestMethod -Uri "$baseUrl/api/auth/status" -TimeoutSec 5
    Add-Result 'Sign-in mode reported truthfully as NotConfigured' ($status.mode -eq 'NotConfigured' -and -not $status.isAuthenticated) "mode=$($status.mode)"
    Add-Result 'Protected API returns 401 without a session' ((Get-Status '/api/dashboard/summary') -eq 401)
    $marker = Join-Path $work 'state\service.running'
    Add-Result 'Run marker written while running' (Test-Path -LiteralPath $marker)

    # 4. Unclean stop, then restart: the interruption must be detected.
    Stop-Process -Id $first.Id -Force
    $first.WaitForExit()
    $second = Start-Noc
    Start-Sleep -Seconds 2
    $logText = (Get-ChildItem -Path (Join-Path $work 'logs') -Filter 'noc-*.json' | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n"
    Add-Result 'Restart after unclean stop is detected and logged' ($logText -match 'did not stop cleanly')
    Stop-Process -Id $second.Id -Force
    $second.WaitForExit()
}
finally {
    foreach ($name in 'ASPNETCORE_ENVIRONMENT', 'NOC_Hosting__DataDirectory', 'NOC_Database__Provider', 'NOC_ConnectionStrings__Noc', 'NOC_Authentication__Mode') {
        Remove-Item -Path "Env:\$name" -ErrorAction SilentlyContinue
    }
}

$results | Format-Table -AutoSize | Out-Host
$failed = @($results | Where-Object Result -eq 'Fail').Count
if ($failed -gt 0) {
    Write-Host "Smoke test FAILED ($failed check(s)). Working folder kept for inspection: $work"
    exit 1
}
Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'Smoke test passed.'
exit 0
