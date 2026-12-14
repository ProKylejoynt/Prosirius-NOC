# Updates

> **Phase 1 status:** administrator-uploaded update packages, with integrity/trust validation, staging, pre-update backup, transactional migration, health verification and automatic rollback, are **Phase 8** work (Master §15.3). The UI has no upload function yet, and uploaded content is never executed. Until then, use the manual procedure below.

## Manual update

1. On the build machine: `scripts\validate.ps1` must pass. Then run `dotnet publish src\Prosirius.Noc.Web -c Release -o artifacts\publish`. Record the commit and a SHA-256 of the publish folder.
2. On the host, take a **backup** (`backup-recovery.md`) and copy the current install folder to `C:\Program Files\Prosirius\NOC.previous`.
3. `.\deploy\windows\Install-NocService.ps1 -SourcePath <new publish folder>`. This stops the service and copies files. Your `appsettings.Production.json` is kept.
4. Apply migrations: `& 'C:\Program Files\Prosirius\NOC\Prosirius.Noc.Web.exe' --migrate`, with `ASPNETCORE_ENVIRONMENT=Production`. PostgreSQL migrations are transactional, so a failed migration leaves the schema unchanged.
5. `Start-Service ProsiriusNoc`, then check `/health/ready`, the version on the **System** page, and sign-in.

## Rollback

1. `Stop-Service ProsiriusNoc`.
2. If migrations ran, restore the pre-update database backup. Do not rely on down-migrations.
3. Copy `NOC.previous` back to `C:\Program Files\Prosirius\NOC`.
4. Start the service and verify as above.

## .NET runtime security updates

NOC is framework-dependent: it runs on the shared .NET 10 runtime installed on the host, and picks up the newest installed 10.0.x patch at start-up. A runtime security advisory therefore needs the host updated, not a rebuild.

1. Find the latest 10.0 patch and its `dotnet-hosting-win.exe` checksum in Microsoft's release list: `https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json`.
2. Download the hosting bundle from `builds.dotnet.microsoft.com`. Check that its SHA-512 matches the published hash (`Get-FileHash <file> -Algorithm SHA512`) and that `Get-AuthenticodeSignature <file>` is **Valid**, signed by Microsoft Corporation.
3. In PowerShell as Administrator: `<file> /install /quiet /norestart`. It installs side by side; older patches stay.
4. `Restart-Service ProsiriusNoc`, so the service loads the new runtime. Check `/health/ready`.
5. Confirm the loaded runtime: `(Get-Process -Id (Get-CimInstance Win32_Service -Filter "Name='ProsiriusNoc'").ProcessId).Modules | Where-Object ModuleName -eq 'coreclr.dll' | Select-Object FileName`. The path shows the version.

History: 2026-12-14, 10.0.15 → 10.0.16 for CVE-2026-128145 (GHSA-jhxf-6qff-p2jg).
