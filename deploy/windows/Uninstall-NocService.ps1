#Requires -Version 5.1
<#
.SYNOPSIS
    Removes the Prosirius NOC Windows service registration.

.DESCRIPTION
    Stops and deletes the service. Program files are removed only with -RemoveProgramFiles.
    The data folder (logs, Data Protection keys, secrets.json, state) is NEVER removed by this script. Encrypted
    connector secrets cannot be recovered without the key ring, so deleting it is a separate, deliberate manual step
    taken after a verified backup (docs/operations/backup-recovery.md).

    Requires an elevated PowerShell session. Supports -WhatIf.
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [ValidatePattern('^[A-Za-z][A-Za-z0-9]{2,63}$')]
    [string] $ServiceName = 'ProsiriusNoc',

    [string] $InstallPath = (Join-Path $env:ProgramFiles 'Prosirius\NOC'),

    [switch] $RemoveProgramFiles
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $WhatIfPreference) {
    $principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run this script from an elevated PowerShell session (Run as administrator).'
    }
}

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if (-not $service) {
    Write-Host "Service '$ServiceName' is not installed."
}
else {
    if ($service.Status -ne 'Stopped' -and $PSCmdlet.ShouldProcess($ServiceName, 'Stop service')) {
        Stop-Service -Name $ServiceName
        $service.WaitForStatus('Stopped', [TimeSpan]::FromMinutes(2))
    }
    if ($PSCmdlet.ShouldProcess($ServiceName, 'Delete service registration')) {
        & sc.exe delete $ServiceName | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "sc.exe delete failed with exit code $LASTEXITCODE." }
    }
}

if ($RemoveProgramFiles -and (Test-Path -LiteralPath $InstallPath)) {
    if ($PSCmdlet.ShouldProcess($InstallPath, 'Remove program files')) {
        Remove-Item -LiteralPath $InstallPath -Recurse -Force
    }
}

Write-Host 'The data folder (logs, keys, secrets.json, state) was left in place.'
