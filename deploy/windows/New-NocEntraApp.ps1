#Requires -Version 5.1
#Requires -Modules Microsoft.Graph.Authentication, Microsoft.Graph.Applications
<#
.SYNOPSIS
    Creates the Microsoft Entra ID app registration for Prosirius NOC sign-in and wires the NOC configuration.

.DESCRIPTION
    You sign in to Microsoft Graph yourself (browser prompt) as a user allowed to register applications and assign
    them, such as an Application Administrator or Cloud Application Administrator. Nothing here sees your password.

    The script:
      1. Creates a certificate in LocalMachine\My (non-exportable private key, RSA 2048, 2-year validity) and grants
         NT SERVICE\<ServiceName> read access to its private key. There is no client secret.
      2. Creates a single-tenant app registration: Web redirect https://<HostName>/signin-oidc, the certificate as its
         credential, no ID-token implicit grant, and group claims limited to groups assigned to the application.
      3. Creates the enterprise application (service principal) with "assignment required" on.
      4. Optionally assigns an existing security group (-AdministratorsGroupId) to the application and maps it to the
         System Administrator role in the NOC bootstrap configuration.
      5. Updates <InstallPath>\appsettings.Production.json (Authentication:Mode=Entra plus tenant, client and
         thumbprint). These values are not secrets.

    Graph permissions requested (delegated): Application.ReadWrite.All, plus AppRoleAssignment.ReadWrite.All and
    Group.Read.All only when -AdministratorsGroupId is given.

    Requires an elevated PowerShell session (certificate store and key ACL).

.EXAMPLE
    .\New-NocEntraApp.ps1 -HostName noc.prosirius.local -AdministratorsGroupId 00000000-0000-0000-0000-000000000000
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[A-Za-z0-9]([A-Za-z0-9-]{0,62})(\.[A-Za-z0-9]([A-Za-z0-9-]{0,62}))*$')]
    [string] $HostName,

    [string] $DisplayName = 'Prosirius NOC',

    [Guid] $AdministratorsGroupId,

    [string] $TenantId,

    [string] $ServiceName = 'ProsiriusNoc',

    [string] $InstallPath = (Join-Path $env:ProgramFiles 'Prosirius\NOC'),

    [switch] $SkipConfigUpdate
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $WhatIfPreference -and -not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated PowerShell session.'
}

$redirectUri = "https://$HostName/signin-oidc"
$scopes = @('Application.ReadWrite.All')
if ($AdministratorsGroupId) { $scopes += 'AppRoleAssignment.ReadWrite.All', 'Group.Read.All' }

Write-Host "Signing in to Microsoft Graph. Complete the Microsoft sign-in prompt (scopes: $($scopes -join ', '))." -ForegroundColor Cyan
$connect = @{ Scopes = $scopes; NoWelcome = $true; ContextScope = 'Process' }
if ($TenantId) { $connect.TenantId = $TenantId }
Connect-MgGraph @connect
$cert = $null
$app = $null
try {
    $context = Get-MgContext
    $tenant = $context.TenantId
    Write-Host "Signed in as $($context.Account) to tenant $tenant."

    $existing = @(Get-MgApplication -Filter "displayName eq '$($DisplayName.Replace("'", "''"))'" -All)
    if ($existing.Count -gt 0) {
        throw "An app registration named '$DisplayName' already exists (client ID $($existing[0].AppId)). Remove it or pass a different -DisplayName; this script does not modify existing registrations."
    }

    $group = $null
    if ($AdministratorsGroupId) {
        $group = Invoke-MgGraphRequest -Method GET -Uri "https://graph.microsoft.com/v1.0/groups/$AdministratorsGroupId`?`$select=id,displayName,securityEnabled"
        if (-not $group.securityEnabled) { throw "Group $AdministratorsGroupId is not a security group." }
        Write-Host "Administrators group: $($group.displayName)"
    }

    # 1. Certificate credential (private key stays on this host).
    $cert = $null
    if ($PSCmdlet.ShouldProcess('Cert:\LocalMachine\My', 'Create NOC Entra client certificate')) {
        $cert = New-SelfSignedCertificate -Subject "CN=$DisplayName Entra client ($HostName)" -CertStoreLocation 'Cert:\LocalMachine\My' `
            -KeyAlgorithm RSA -KeyLength 2048 -KeyExportPolicy NonExportable -KeyUsage DigitalSignature `
            -Provider 'Microsoft Software Key Storage Provider' `
            -NotAfter (Get-Date).AddYears(2) -FriendlyName "$DisplayName Entra client"
        $rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
        $keyName = $rsa.Key.UniqueName
        # CNG machine keys live in Crypto\Keys; legacy CryptoAPI machine keys in Crypto\RSA\MachineKeys.
        $keyPath = @('Microsoft\Crypto\Keys', 'Microsoft\Crypto\RSA\MachineKeys') |
            ForEach-Object { Join-Path (Join-Path $env:ProgramData $_) $keyName } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (-not $keyPath) { throw "Private key file '$keyName' was not found under $env:ProgramData\Microsoft\Crypto." }
        if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
            & icacls.exe $keyPath /grant "NT SERVICE\${ServiceName}:R" | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Could not grant the service read access to the certificate private key.' }
        }
        else {
            Write-Warning "Service '$ServiceName' is not installed yet: after installing it, grant NT SERVICE\$ServiceName read access to $keyPath."
        }
        Write-Host "Certificate $($cert.Thumbprint) created (expires $($cert.NotAfter.ToString('yyyy-MM-dd')))."
    }

    # 2. App registration.
    $app = $null
    if ($PSCmdlet.ShouldProcess($DisplayName, 'Create single-tenant app registration')) {
        $app = New-MgApplication -DisplayName $DisplayName -SignInAudience 'AzureADMyOrg' `
            -Web @{ RedirectUris = @($redirectUri); ImplicitGrantSettings = @{ EnableIdTokenIssuance = $false; EnableAccessTokenIssuance = $false } } `
            -GroupMembershipClaims 'ApplicationGroup' `
            -KeyCredentials @(@{ Type = 'AsymmetricX509Cert'; Usage = 'Verify'; Key = $cert.RawData; DisplayName = "NOC service $HostName" }) `
            -Notes 'Prosirius NOC sign-in. Created by deploy/windows/New-NocEntraApp.ps1. Certificate credential only; no secrets.'
        Write-Host "App registration created: client ID $($app.AppId)."
    }

    # 3. Enterprise application with assignment required.
    $sp = $null
    if ($PSCmdlet.ShouldProcess($DisplayName, 'Create enterprise application (assignment required)')) {
        $sp = New-MgServicePrincipal -AppId $app.AppId -AppRoleAssignmentRequired:$true -Tags @('WindowsAzureActiveDirectoryIntegratedApp')
    }

    # 4. Assign the administrators group (default access role).
    if ($group -and $PSCmdlet.ShouldProcess($group.displayName, 'Assign group to the enterprise application')) {
        New-MgServicePrincipalAppRoleAssignedTo -ServicePrincipalId $sp.Id -PrincipalId $AdministratorsGroupId -ResourceId $sp.Id -AppRoleId ([Guid]::Empty) | Out-Null
        Write-Host "Assigned group '$($group.displayName)' to the application."
    }

    # 5. NOC configuration (non-secret values).
    $configPath = Join-Path $InstallPath 'appsettings.Production.json'
    if (-not $SkipConfigUpdate -and $app -and $PSCmdlet.ShouldProcess($configPath, 'Set Authentication:Mode=Entra and Entra values')) {
        if (Test-Path -LiteralPath $configPath) {
            $config = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
        }
        else {
            New-Item -ItemType Directory -Force -Path $InstallPath | Out-Null
            $config = [pscustomobject]@{}
        }
        foreach ($section in 'Authentication', 'Entra') {
            if (-not ($config.PSObject.Properties.Name -contains $section)) { $config | Add-Member -NotePropertyName $section -NotePropertyValue ([pscustomobject]@{}) }
        }
        $config.Authentication | Add-Member -Force -NotePropertyName Mode -NotePropertyValue 'Entra'
        if ($group) {
            $mappings = @()
            if ($config.Authentication.PSObject.Properties.Name -contains 'BootstrapGroupMappings') {
                $mappings = @($config.Authentication.BootstrapGroupMappings | Where-Object { $_.GroupObjectId -ne "$AdministratorsGroupId" })
            }
            $mappings += [pscustomobject]@{ GroupObjectId = "$AdministratorsGroupId"; Role = 'SystemAdministrator'; Description = "$($group.displayName) (initial NOC administrators)" }
            $config.Authentication | Add-Member -Force -NotePropertyName BootstrapGroupMappings -NotePropertyValue $mappings
        }
        $config.Entra | Add-Member -Force -NotePropertyName Instance -NotePropertyValue 'https://login.microsoftonline.com/'
        $config.Entra | Add-Member -Force -NotePropertyName TenantId -NotePropertyValue $tenant
        $config.Entra | Add-Member -Force -NotePropertyName ClientId -NotePropertyValue $app.AppId
        $config.Entra | Add-Member -Force -NotePropertyName CallbackPath -NotePropertyValue '/signin-oidc'
        $config.Entra | Add-Member -Force -NotePropertyName ClientCertificateThumbprint -NotePropertyValue $cert.Thumbprint
        [IO.File]::WriteAllText($configPath, ($config | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding($false)))
        Write-Host "Updated $configPath. Restart the service to apply."
    }

    Write-Host ''
    Write-Host 'Microsoft sign-in registration complete:' -ForegroundColor Green
    Write-Host "  Tenant ID:     $tenant"
    if ($app) { Write-Host "  Client ID:     $($app.AppId)" }
    if ($cert) { Write-Host "  Certificate:   $($cert.Thumbprint) (LocalMachine\My)" }
    Write-Host "  Redirect URI:  $redirectUri"
    Write-Host '  Next: assign further NOC groups in Entra (Enterprise applications -> Users and groups), map them in NOC (Access -> Entra group mappings).'
}
catch {
    # Leave nothing half-made on this host: a certificate without an app registration is useless.
    if ($cert -and -not $app) {
        Remove-Item -LiteralPath "Cert:\LocalMachine\My\$($cert.Thumbprint)" -DeleteKey -ErrorAction SilentlyContinue
        Write-Warning "Removed certificate $($cert.Thumbprint) because the app registration was not created."
    }
    throw
}
finally {
    Disconnect-MgGraph -ErrorAction SilentlyContinue | Out-Null
}
