# Deployment (Windows service)

The design is in ADR 0009.

**Current target host (`PRO-UTELOGY-DEMO`), installed 2026-12-08:**
- **Host name:** `noc.prosirius.local`. DNS A record → `10.10.0.164` (added 2026-12-09); the service answers on that address. The server itself also has a hosts entry → `127.0.0.1`.
- **Certificate:** **interim** self-signed `CN=noc.prosirius.local` (`AllowInvalid=true`, not in the trusted root store). Replace it with a CA-issued certificate and set `AllowInvalid=false`.
- **Service:** `ProsiriusNoc` as `NT SERVICE\ProsiriusNoc`, depending on `postgresql-x64-17`.
- **Database:** PostgreSQL 17 database `noc`, login `noc_app`. Benchmark results are in ADR 0004.
- **First administrator:** local account `noc-admin`.
- **Microsoft sign-in:** registered (`entra-id.md`), but no group is assigned yet.
- **PostgreSQL:** listens on `localhost` only (set 2026-12-09 with `ALTER SYSTEM SET listen_addresses = 'localhost'` and a service restart; restart `ProsiriusNoc` afterwards, because stopping PostgreSQL with `-Force` stops it too).
- **Still open:** the firewall rule for TCP 443.

## 1. Build (build machine)

```powershell
powershell -File scripts\validate.ps1          # must pass
dotnet publish src\Prosirius.Noc.Web -c Release -o artifacts\publish
```

The publish output is framework-dependent and includes the built UI in `wwwroot`.

## 2. Host prerequisites (target host, administrator)

1. **ASP.NET Core Runtime 10.0** (x64). The Hosting Bundle is not required because there is no IIS.
2. **PostgreSQL** (ADR 0004):
   - Install the current supported major version as a Windows service, listening on `localhost` only.
   - Then run `deploy\windows\New-NocDatabase.ps1` elevated (add `-BenchmarkDatabase noc_bench` for an ADR 0004 benchmark database). It:
     - prompts, through psql, for the `postgres` superuser password;
     - creates or rotates the login `noc_app` with a generated 40-character password that is never displayed;
     - creates the database `noc` owned by that login;
     - writes `ConnectionStrings:Noc` to the protected `secrets.json`.
   - Re-running it rotates the password.
   - If the `postgres` password is unknown, reset it locally. Temporarily allow `trust` only for `postgres` from 127.0.0.1/::1 at the top of `pg_hba.conf`, reload, run `psql -h 127.0.0.1 -U postgres -c "\password postgres"`, then restore the original file and reload.
3. **HTTPS certificate** for the internal DNS name in `LocalMachine\My`. Trust in the internal PKI must be confirmed with Prosirius IT.
4. **DNS** record for the internal host name, and an inbound **firewall** rule for TCP 443 limited to the office network.

## 3. Install

```powershell
# Elevated PowerShell on the host
.\deploy\windows\Install-NocService.ps1 -SourcePath <publish folder> -WhatIf   # review
.\deploy\windows\Install-NocService.ps1 -SourcePath <publish folder>
```

The service is made dependent on the local PostgreSQL service (`-DatabaseServiceName`, default `postgresql-x64-17`; pass `''` for a remote database). Re-running the script updates the binaries and keeps `appsettings.Production.json` and `secrets.json`.

Then:

1. Copy `deploy\windows\appsettings.Production.template.json` to `C:\Program Files\Prosirius\NOC\appsettings.Production.json` and fill in the host name, certificate subject and (later) Entra values. No secrets go in this file.
2. Create `C:\ProgramData\Prosirius\NOC\config\secrets.json` with `New-NocDatabase.ps1` (above), or from `deploy\windows\secrets.template.json`. The `config` folder is SYSTEM/Administrators full control and service read only, and files in it inherit that.
3. Grant `NT SERVICE\ProsiriusNoc` **Read** on the certificate's private key: `certlm.msc` → certificate → *All Tasks → Manage Private Keys*.
4. Apply the database schema:
   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = 'Production'
   & 'C:\Program Files\Prosirius\NOC\Prosirius.Noc.Web.exe' --migrate
   ```
5. Start the service with `Start-Service ProsiriusNoc`, then check `https://<internal-dns-name>/health/ready` (expect `200`) and `/health/live`.
6. Create the first administrator (local account, ADR 0010) from an **elevated** console. You type the display name and the password (twice, hidden); nothing is passed on the command line:
   ```powershell
   Set-Location 'C:\Program Files\Prosirius\NOC'
   $env:ASPNETCORE_ENVIRONMENT = 'Production'
   .\Prosirius.Noc.Web.exe --create-local-admin noc-admin
   ```
   It needs `Authentication:LocalAccounts:Enabled=true`. On success it exits with code 0 and audits `local-account.create`.
7. Until `entra-id.md` is complete, sign-in offers only local accounts. That is the expected, truthful state.

## 4. Verify service recovery

Run these as an administrator in a maintenance window:

1. `sc.exe qfailure ProsiriusNoc` shows restart actions at 60 s, 60 s and 300 s.
2. Terminate the process (`Stop-Process -Name Prosirius.Noc.Web -Force`). Windows restarts the service after about 60 s.
3. **System** status and **Audit** show `service.recovered-after-interruption`.

Measured on `PRO-UTELOGY-DEMO` (2026-12-08): ready again 63 s after the kill, with the audit event recorded. After the Windows Update reboots on 2026-12-09, the service started automatically.

## Uninstall

`.\deploy\windows\Uninstall-NocService.ps1 [-RemoveProgramFiles]`. The data folder is never deleted by the script.
