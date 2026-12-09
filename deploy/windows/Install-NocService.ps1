#Requires -Version 5.1
<#
.SYNOPSIS
    Installs or updates the Prosirius NOC Windows service (ADR 0009).

.DESCRIPTION
    - Copies a published build (dotnet publish output) into the install folder.
    - Creates the data folder layout (logs, keys, state, config) and applies least-privilege ACLs:
        * install folder: Read & execute for NT SERVICE\<ServiceName>
        * data folder:    Modify for NT SERVICE\<ServiceName>
        * config folder:  inheritance removed; SYSTEM and Administrators Full, service account Read only
    - Registers the service (Automatic (Delayed Start), virtual account NT SERVICE\<ServiceName>), its description,
      recovery actions and the ASPNETCORE_ENVIRONMENT value.

    It does NOT write secrets, generate certificates, open firewall ports, run database migrations or start the
    service unless -Start is given. Those are deliberate operator steps (docs/operations/deployment.md).

    Requires an elevated PowerShell session. Supports -WhatIf.

.EXAMPLE
    .\Install-NocService.ps1 -SourcePath C:\Staging\noc-publish -WhatIf
.EXAMPLE
    .\Install-NocService.ps1 -SourcePath C:\Staging\noc-publish
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)]
    [string] $SourcePath,

    [string] $InstallPath = (Join-Path $env:ProgramFiles 'Prosirius\NOC'),

    [string] $DataPath = (Join-Path $env:ProgramData 'Prosirius\NOC'),

    [ValidatePattern('^[A-Za-z][A-Za-z0-9]{2,63}$')]
    [string] $ServiceName = 'ProsiriusNoc',

    [ValidateSet('Production', 'Staging')]
    [string] $EnvironmentName = 'Production',

    # Local PostgreSQL service the NOC depends on, so Windows starts it first and stops it last (a reboot otherwise
    # stops the database under the NOC: its final audit write fails and the next start reports an unclean stop).
    # Pass '' when the database is on another host.
    [string] $DatabaseServiceName = 'postgresql-x64-17',

    [switch] $Start
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$exeName = 'Prosirius.Noc.Web.exe'
$serviceAccount = "NT SERVICE\$ServiceName"
$systemSid = '*S-1-5-18'
$adminsSid = '*S-1-5-32-544'

function Assert-Administrator {
    $principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run this script from an elevated PowerShell session (Run as administrator).'
    }
}

function Invoke-Native {
    param([string] $File, [string[]] $Arguments)
    & $File @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$File $($Arguments -join ' ') failed with exit code $LASTEXITCODE." }
}

if (-not $WhatIfPreference) { Assert-Administrator }

$SourcePath = (Resolve-Path -LiteralPath $SourcePath).Path
if (-not (Test-Path -LiteralPath (Join-Path $SourcePath $exeName))) {
    throw "$exeName was not found in '$SourcePath'. Pass the output folder of 'dotnet publish' (docs/operations/deployment.md)."
}
if (Test-Path -LiteralPath (Join-Path $SourcePath 'config\secrets.json')) {
    throw "The publish folder contains config\secrets.json. Secrets must never be shipped with the build."
}

$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existing -and $existing.Status -ne 'Stopped') {
    if ($PSCmdlet.ShouldProcess($ServiceName, 'Stop service before updating files')) {
        Stop-Service -Name $ServiceName
        $existing.WaitForStatus('Stopped', [TimeSpan]::FromMinutes(2))
    }
}

# ---- Files ----
if ($PSCmdlet.ShouldProcess($InstallPath, "Copy published build from $SourcePath")) {
    New-Item -ItemType Directory -Force -Path $InstallPath | Out-Null
    # Copy without purging so an operator-maintained appsettings.Production.json is preserved.
    Copy-Item -Path (Join-Path $SourcePath '*') -Destination $InstallPath -Recurse -Force
}

foreach ($sub in @('', 'logs', 'keys', 'state', 'config')) {
    $dir = Join-Path $DataPath $sub
    if ($PSCmdlet.ShouldProcess($dir, 'Create data folder')) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
}

# ---- Service registration ----
# sc.exe takes "option=" and its value as separate arguments. The quoted binary path is set through New-Service or the
# registry because Windows PowerShell 5.1 does not reliably pass embedded quotes to native programs.
$imagePath = '"' + (Join-Path $InstallPath $exeName) + '"'
$serviceKey = "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName"
if (-not $existing) {
    if ($PSCmdlet.ShouldProcess($ServiceName, "Create service running as $serviceAccount")) {
        New-Service -Name $ServiceName -BinaryPathName $imagePath -DisplayName 'Prosirius NOC' -StartupType Automatic | Out-Null
    }
}
elseif ($PSCmdlet.ShouldProcess($ServiceName, 'Update service binary path')) {
    Set-ItemProperty -Path $serviceKey -Name ImagePath -Type ExpandString -Value $imagePath
}

if ($PSCmdlet.ShouldProcess($ServiceName, "Run as $serviceAccount with delayed automatic start")) {
    Invoke-Native sc.exe @('config', $ServiceName, 'obj=', $serviceAccount, 'start=', 'delayed-auto')
}

if ($DatabaseServiceName) {
    if (-not (Get-Service -Name $DatabaseServiceName -ErrorAction SilentlyContinue)) {
        throw "Database service '$DatabaseServiceName' was not found. Pass -DatabaseServiceName with the local PostgreSQL service name, or '' if the database is remote."
    }
    if ($PSCmdlet.ShouldProcess($ServiceName, "Depend on $DatabaseServiceName (start after it, stop before it)")) {
        Invoke-Native sc.exe @('config', $ServiceName, 'depend=', $DatabaseServiceName)
    }
}
elseif ($PSCmdlet.ShouldProcess($ServiceName, 'Remove service dependencies (remote database)')) {
    Invoke-Native sc.exe @('config', $ServiceName, 'depend=', '/')
}

if ($PSCmdlet.ShouldProcess($ServiceName, 'Set description, recovery actions and environment')) {
    Set-ItemProperty -Path $serviceKey -Name Description -Value 'Prosirius NOC monitoring platform (web application and background jobs).'
    # Restart after 60 s, 60 s, then 5 min; reset the failure count after one day.
    Invoke-Native sc.exe @('failure', $ServiceName, 'reset=', '86400', 'actions=', 'restart/60000/restart/60000/restart/300000')
    # Also apply recovery when the process stops with a non-zero exit code rather than crashing.
    Invoke-Native sc.exe @('failureflag', $ServiceName, '1')

    # Non-secret environment only. Secrets belong in <DataPath>\config\secrets.json (ADR 0006).
    $environment = @("ASPNETCORE_ENVIRONMENT=$EnvironmentName")
    if ($DataPath -ne (Join-Path $env:ProgramData 'Prosirius\NOC')) {
        $environment += "NOC_Hosting__DataDirectory=$DataPath"
    }
    Set-ItemProperty -Path $serviceKey -Name Environment -Type MultiString -Value $environment
}

# ---- ACLs (after the service exists so its virtual account SID resolves) ----
if ($PSCmdlet.ShouldProcess($InstallPath, "Grant $serviceAccount read & execute")) {
    Invoke-Native icacls.exe @($InstallPath, '/grant', "${serviceAccount}:(OI)(CI)RX", '/T', '/Q')
}
if ($PSCmdlet.ShouldProcess($DataPath, "Grant $serviceAccount modify")) {
    Invoke-Native icacls.exe @($DataPath, '/grant', "${serviceAccount}:(OI)(CI)M", '/T', '/Q')
}
$configPath = Join-Path $DataPath 'config'
if ($PSCmdlet.ShouldProcess($configPath, 'Restrict to SYSTEM, Administrators (full) and the service account (read)')) {
    # Protect the folder itself (no /T: on a file the (OI)(CI) grants do not apply, so stripping inheritance would
    # leave it with an empty DACL), then make existing files inherit exactly the folder's ACL.
    Invoke-Native icacls.exe @($configPath, '/inheritance:r', '/grant:r', "${systemSid}:(OI)(CI)F", "${adminsSid}:(OI)(CI)F", "${serviceAccount}:(OI)(CI)R", '/Q')
    if (Get-ChildItem -LiteralPath $configPath -Force) {
        Invoke-Native icacls.exe @((Join-Path $configPath '*'), '/reset', '/T', '/Q')
    }
}

Write-Host ''
if ($WhatIfPreference) { Write-Host 'WhatIf: no changes were made.' }
else { Write-Host "Service '$ServiceName' is registered as $serviceAccount." }
Write-Host 'Before starting it for the first time:'
Write-Host "  1. Put non-secret settings in $InstallPath\appsettings.Production.json (template: deploy\windows\appsettings.Production.template.json)."
Write-Host "  2. Put the database connection string (and Entra client secret if no certificate) in $configPath\secrets.json."
Write-Host "  3. Grant $serviceAccount read access to the HTTPS certificate's private key."
Write-Host "  4. Run migrations: & '$InstallPath\$exeName' --migrate   (with ASPNETCORE_ENVIRONMENT=$EnvironmentName)"
Write-Host "  5. Start-Service $ServiceName and check https://<internal-dns-name>/health/ready"

if ($Start -and $PSCmdlet.ShouldProcess($ServiceName, 'Start service')) {
    Start-Service -Name $ServiceName
    (Get-Service -Name $ServiceName).WaitForStatus('Running', [TimeSpan]::FromMinutes(2))
    Write-Host "Service '$ServiceName' is running."
}
